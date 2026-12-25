using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Levels;

namespace FrostbiteMounts;

/// <summary>
/// A level's logic as it plays.
/// </summary>
public sealed class FrostbiteLogic : Component
{
	/// <summary>
	/// The level's graph: "{mount}:{level}".
	/// </summary>
	[Property] public string Key { get; set; }

	[Property] public string Mount { get; set; }

	public sealed record Graph( IReadOnlyList<LevelLogicNode> Nodes, ILookup<int, LevelLogicEdge> Edges, IReadOnlyList<LevelTimeline> Timelines,
		IReadOnlyList<LevelSwitch> Switches, IReadOnlyList<LevelBreakable> Breakables, IReadOnlyList<LevelDriver> Drivers, IReadOnlyDictionary<int, string> Sounds,
		IReadOnlyList<LevelFade> Fades );

	static readonly Dictionary<string, Graph> Graphs = new();

	public static void Register( string key, LevelReader level, Func<string, string> soundPath )
	{
		var sounds = new Dictionary<int, string>();
		for ( int i = 0; i < level.Logic.Count; i++ )
			if ( level.Logic[i] is { Kind: LevelLogicKind.Sound, Asset: { } sound } ) sounds[i] = soundPath( sound );
		Graphs[key] = new Graph( level.Logic.ToList(), level.LogicEdges.ToLookup( e => e.From ), level.Timelines.ToList(), level.Switches.ToList(), level.Breakables.ToList(), level.Drivers.ToList(), sounds, level.Fades.ToList() );
	}

	Graph _graph;
	readonly Dictionary<int, List<FrostbiteSwitched>> _enabled = new(), _visible = new();
	readonly Dictionary<int, List<FrostbiteAnimated>> _animated = new();
	ILookup<int, FrostbiteAnimated> _started;
	readonly Dictionary<int, bool> _switchState = new();
	readonly Dictionary<int, HashSet<int>> _gateInputs = new();
	readonly List<(TimeUntil When, int Node)> _pending = new();
	readonly Dictionary<int, (RealTimeSince Since, float Last)> _playing = new();
	readonly Dictionary<int, int> _startedAt = new();
	readonly HashSet<int> _finished = new();
	int _starts;
	readonly Dictionary<int, GameObject> _running = new();
	HashSet<int> _stoppable;
	readonly Dictionary<int, bool> _bools = new();
	ILookup<int, int> _compares, _switchCompares;
	readonly Dictionary<int, int> _moves = new();

	protected override void OnStart()
	{
		if ( Key is null || !Graphs.TryGetValue( Key, out _graph ) ) return;
		for ( int i = 0; i < _graph.Nodes.Count; i++ )
			if ( _graph.Nodes[i] is { Kind: LevelLogicKind.Timeline } n ) _timelineNode.TryAdd( n.Index, i );
		foreach ( var s in GameObject.Components.GetAll<FrostbiteSwitched>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( s.Enabled >= 0 ) Bucket( _enabled, s.Enabled ).Add( s );
			if ( s.Visible >= 0 ) Bucket( _visible, s.Visible ).Add( s );
		}
		foreach ( var a in GameObject.Components.GetAll<FrostbiteAnimated>( FindMode.EverythingInSelfAndDescendants ) )
			if ( a.Driver >= 0 && a.Driver < _graph.Drivers.Count )
				(_animated.TryGetValue( a.Driver, out var list ) ? list : _animated[a.Driver] = new()).Add( a );
		_started = GameObject.Components.GetAll<FrostbiteAnimated>( FindMode.EverythingInSelfAndDescendants )
			.Where( a => a.Driver < 0 && a.Animation >= 0 && !a.Loops ).ToLookup( a => a.Animation );
		_stoppable = _graph.Edges.SelectMany( g => g ).Where( e => e.Input == StopEvent ).Select( e => e.To ).ToHashSet();
		_compares = Enumerable.Range( 0, _graph.Nodes.Count ).Where( i => _graph.Nodes[i] is { Kind: LevelLogicKind.CompareBool, Index: >= 0 } )
			.ToLookup( i => _graph.Nodes[i].Index );
		_switchCompares = Enumerable.Range( 0, _graph.Nodes.Count ).Where( i => _graph.Nodes[i] is { Kind: LevelLogicKind.CompareBool, Switch: >= 0 } )
			.ToLookup( i => _graph.Nodes[i].Switch );
		foreach ( var m in GameObject.Components.GetAll<FrostbiteMover>( FindMode.EverythingInSelfAndDescendants ) )
			foreach ( var t in m.Clips.Select( c => c.Timeline ).Where( t => t >= 0 ).Distinct() ) _moves[t] = _moves.GetValueOrDefault( t ) + 1;
		ApplyStart();
		foreach ( var values in GameObject.Components.GetAll<FrostbiteShaderValues>( FindMode.EverythingInSelfAndDescendants ) )
			foreach ( var v in values.Values ) StartOwn( v.Timeline );
		FindEvents();
	}

	/// <summary>Takes in a part that comes in as the level plays, as its switches stand.</summary>
	internal void Join( FrostbiteSwitched part )
	{
		if ( _graph is null ) return;
		if ( part.Enabled >= 0 ) Bucket( _enabled, part.Enabled ).Add( part );
		if ( part.Visible >= 0 ) Bucket( _visible, part.Visible ).Add( part );
		if ( !_switchState.GetValueOrDefault( part.Enabled, true ) ) part.SetEnabled( false );
		if ( !_switchState.GetValueOrDefault( part.Visible, true ) ) part.SetVisible( false );
	}

	/// <summary>Lists the level's events again, once all its parts are in.</summary>
	internal void Settle()
	{
		if ( _graph is not null ) FindEvents();
	}

	// The level as it starts: each switch at its timeline's first frame if it sets one, else on.
	void ApplyStart()
	{
		for ( int i = 0; i < _graph.Switches.Count; i++ )
		{
			var sw = _graph.Switches[i];
			if ( sw.ByLogic ) { Apply( i, sw.Bool >= 0 ? BoolOf( sw.Bool ) != sw.Invert : sw.Track != 0 ); continue; }
			var timeline = _graph.Timelines[sw.Timeline];
			Apply( i, !timeline.FirstFrame || timeline.Bools[sw.Track].At( 0 ) );
		}
		foreach ( var d in _animated.Keys ) Drive( d, 0 );
		foreach ( var group in _started ) foreach ( var a in group ) if ( a.IsValid() ) a.SetTime( 0 );
		// Compares that fire as the level starts (a lift's doors open by one), all on the bools' starting values.
		var starting = Enumerable.Range( 0, _graph.Nodes.Count )
			.Where( i => _graph.Nodes[i] is { Kind: LevelLogicKind.CompareBool } compare && ((int)compare.B & 1) != 0 )
			.Select( i => (Node: i, Event: CompareEvent( i )) ).ToList();
		// What they set off is the level's starting state, not something happening: one-shot sounds stay silent.
		_settingUp = true;
		try { foreach ( var (node, ev) in starting ) Send( node, ev ); }
		finally { _settingUp = false; }
	}

	bool _settingUp;

	bool BoolOf( int node ) => _bools.TryGetValue( node, out var value ) ? value : _graph.Nodes[node].A != 0;

	int CompareEvent( int node )
	{
		var n = _graph.Nodes[node];
		bool value = n.Index >= 0 ? BoolOf( n.Index ) : n.Switch >= 0 ? _switchState.GetValueOrDefault( n.Switch, true ) : n.A != 0;
		return value ? OnTrueEvent : OnFalseEvent;
	}

	void Compare( int node ) => Send( node, CompareEvent( node ) );

	public bool HasPlayed( int timeline ) => _finished.Contains( timeline );

	void Drive( int driver, float time )
	{
		var d = _graph.Drivers[driver];
		float value = d.At( _graph.Timelines[d.Timeline], time );
		foreach ( var a in _animated[driver] ) if ( a.IsValid() ) a.SetTime( value );
	}

	public sealed record LevelEvent( int Timeline, string Name, int Meshes, IReadOnlyList<int> Breakables, bool Weather = false );

	// Timelines that aren't started by a switch and swap meshes, then those fading the level's look.
	public IReadOnlyList<LevelEvent> Events { get; private set; } = Array.Empty<LevelEvent>();

	void FindEvents()
	{
		var events = new List<LevelEvent>();
		var names = new Dictionary<string, int>();
		var used = UsedByPlayers();
		for ( int t = 0; t < _graph.Timelines.Count; t++ )
		{
			var timeline = _graph.Timelines[t];
			if ( timeline.AutoStart || used.Contains( t ) ) continue;
			int meshes = 0;
			for ( int s = 0; s < _graph.Switches.Count; s++ )
				if ( _graph.Switches[s].Timeline == t )
					meshes += (_enabled.GetValueOrDefault( s )?.Count ?? 0) + (_visible.GetValueOrDefault( s )?.Count ?? 0);
			meshes += _moves.GetValueOrDefault( t );
			if ( meshes == 0 ) continue;
			var name = Label( timeline.Name );
			names[name] = names.GetValueOrDefault( name ) + 1;
			if ( names[name] > 1 ) name = $"{name} #{names[name]}";
			events.Add( new LevelEvent( t, name, meshes, BreakablesBefore( NodeOf( t ) ) ) );
		}
		// Those that change the weather, not a passing flash.
		foreach ( var (t, track) in _graph.Fades.SelectMany( f => f.Sources ).Distinct() )
		{
			if ( events.Any( e => e.Timeline == t ) || NodeOf( t ) is not ( >= 0 and var node ) ) continue;
			var values = _graph.Timelines[t].Floats[track].Values;
			if ( values.Length < 2 || MathF.Abs( values[^1] - values[0] ) < 0.5f ) continue;
			var command = _graph.Edges.SelectMany( g => g ).Where( e => e.To == node && e.Input == StartEvent && _graph.Nodes[e.From].Kind == LevelLogicKind.Command )
				.Select( e => _graph.Nodes[e.From].Asset ).Where( c => !string.IsNullOrEmpty( c ) ).OrderBy( c => c.Length ).FirstOrDefault();
			if ( command is null ) continue;
			events.Add( new LevelEvent( t, char.ToUpperInvariant( command[0] ) + command[1..], 0, Array.Empty<int>(), true ) );
		}
		Events = events;
	}

	// Timelines players set off with a prompt, and those they in turn start: a lift's ride and its doors.
	HashSet<int> UsedByPlayers()
	{
		var seen = Enumerable.Range( 0, _graph.Nodes.Count ).Where( i => _graph.Nodes[i].Kind == LevelLogicKind.Interaction ).ToHashSet();
		var queue = new Queue<int>( seen );
		while ( queue.Count > 0 )
			foreach ( var e in _graph.Edges[queue.Dequeue()] )
				if ( seen.Add( e.To ) ) queue.Enqueue( e.To );
		return seen.Where( i => _graph.Nodes[i].Kind == LevelLogicKind.Timeline ).Select( i => _graph.Nodes[i].Index ).ToHashSet();
	}

	static string Label( string blueprint )
	{
		if ( string.IsNullOrEmpty( blueprint ) ) return "Event";
		var name = blueprint[(blueprint.LastIndexOf( '/' ) + 1)..];
		foreach ( var prefix in new[] { "pf_", "prefab_", "fx_" } )
			if ( name.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) ) name = name[prefix.Length..];
		return name.Replace( '_', ' ' );
	}

	IReadOnlyList<int> BreakablesBefore( int node )
	{
		if ( node < 0 ) return Array.Empty<int>();
		var into = _graph.Edges.SelectMany( g => g ).ToLookup( e => e.To );
		var reached = new HashSet<(int, int)>();
		var seen = new HashSet<int> { node };
		var queue = new Queue<int>();
		queue.Enqueue( node );
		while ( queue.Count > 0 )
			foreach ( var e in into[queue.Dequeue()] )
			{
				reached.Add( (e.From, e.Event) );
				if ( seen.Add( e.From ) ) queue.Enqueue( e.From );
			}
		return Enumerable.Range( 0, _graph.Breakables.Count ).Where( b => reached.Contains( (_graph.Breakables[b].Node, _graph.Breakables[b].Event) ) ).ToList();
	}

	// Sets an event off as the level would; instant plays a weather event through to its end at once.
	void Trigger( int timeline, bool instant = false )
	{
		if ( Events.FirstOrDefault( e => e.Timeline == timeline ) is not { } ev ) return;
		if ( ev.Weather )
		{
			if ( NodeOf( timeline ) is not ( >= 0 and var at ) ) return;
			// The other ways its environments go stop, or their events would undo it.
			foreach ( var fade in _graph.Fades.Where( f => f.Sources.Any( s => s.Timeline == timeline ) ) )
				foreach ( var (other, _) in fade.Sources ) _playing.Remove( other );
			Receive( at, StartEvent );
			if ( instant && _playing.ContainsKey( timeline ) ) _playing[timeline] = (_graph.Timelines[timeline].Length, -1);
			return;
		}
		var unbroken = ev.Breakables.Select( BreakableOf ).Where( b => b.IsValid() && !b.Broken ).ToList();
		if ( unbroken.Count > 0 ) { foreach ( var b in unbroken ) b.Break(); return; }
		if ( !IsPlaying( timeline ) && NodeOf( timeline ) is var node and >= 0 ) Receive( node, StartEvent );
	}

	FrostbiteBreakable BreakableOf( int index ) =>
		GameObject.Components.GetAll<FrostbiteBreakable>( FindMode.EverythingInSelfAndDescendants ).FirstOrDefault( b => b.Index == index );

	void ResetLevel()
	{
		_pending.Clear();
		_playing.Clear();
		foreach ( var looping in _looping ) _playing[looping] = (0, -1);
		_gateInputs.Clear();
		_startedAt.Clear();
		_finished.Clear();
		foreach ( var go in _running.Values ) if ( go.IsValid() ) go.Destroy();
		_running.Clear();
		_bools.Clear();
		foreach ( var b in GameObject.Components.GetAll<FrostbiteBreakable>( FindMode.EverythingInSelfAndDescendants ) ) b.Restore();
		foreach ( var g in GameObject.Components.GetAll<FrostbiteGlass>( FindMode.EverythingInSelfAndDescendants ) ) g.Restore();
		_switchState.Clear();
		_teleported.Clear();
		_steps.Clear();
		ApplyStart();
	}

	// Who may set events off and reset them: the host, and admins.
	internal static bool Allowed( Connection caller ) => caller is null || caller.IsHost || caller.HasPermission( "admin" );

	static FrostbiteLogic Find( string key ) => Game.ActiveScene?.GetAllComponents<FrostbiteLogic>().FirstOrDefault( l => l.Key == key );

	[Rpc.Host]
	public static void RequestTrigger( string key, int timeline )
	{
		if ( Allowed( Rpc.Caller ) ) BroadcastTrigger( key, timeline );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void BroadcastTrigger( string key, int timeline ) => Find( key )?.Trigger( timeline );

	[Rpc.Host]
	public static void RequestWeather( string key, int timeline, bool instant )
	{
		if ( Allowed( Rpc.Caller ) ) BroadcastWeather( key, timeline, instant );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void BroadcastWeather( string key, int timeline, bool instant ) => Find( key )?.Trigger( timeline, instant );

	[Rpc.Host]
	public static void RequestReset( string key )
	{
		if ( Allowed( Rpc.Caller ) ) BroadcastReset( key );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void BroadcastReset( string key ) => Find( key )?.ResetLevel();
	public bool IsPlaying( int timeline ) => _playing.ContainsKey( timeline );

	public float? TimeOf( int timeline ) =>
		_graph is not null && _playing.TryGetValue( timeline, out var p ) ? MathF.Min( p.Since, _graph.Timelines[timeline].Length ) : null;

	public IReadOnlyList<LevelFade> Fades => _graph?.Fades ?? Array.Empty<LevelFade>();

	// How much of a fade's environment shows: the track of whichever of its timelines started last.
	public float WeightOf( LevelFade fade )
	{
		if ( _graph is null || fade.Sources.Count == 0 ) return 0;
		var (timeline, track) = fade.Sources.OrderByDescending( s => _startedAt.GetValueOrDefault( s.Timeline, -1 ) ).First();
		var t = _graph.Timelines[timeline];
		float time = _playing.TryGetValue( timeline, out var p ) ? MathF.Min( p.Since, t.Length ) : _finished.Contains( timeline ) ? t.Length : 0;
		return t.Floats[track].At( time );
	}

	public LevelTimeline TimelineAt( int index ) => _graph is not null && index >= 0 && index < _graph.Timelines.Count ? _graph.Timelines[index] : null;

	static List<FrostbiteSwitched> Bucket( Dictionary<int, List<FrostbiteSwitched>> map, int key ) =>
		map.TryGetValue( key, out var list ) ? list : map[key] = new();

	public void Broke( int node, int ev ) => Send( node, ev );

	void Send( int node, int? ev = null )
	{
		if ( _graph is null ) return;
		foreach ( var e in _graph.Edges[node] )
			if ( ev is null || e.Event == ev ) Receive( e.To, e.Input );
	}

	void Receive( int node, int input )
	{
		var n = _graph.Nodes[node];
		switch ( n.Kind )
		{
			case LevelLogicKind.AndGate:
				var inputs = _gateInputs.TryGetValue( node, out var set ) ? set : _gateInputs[node] = new();
				if ( inputs.Add( input ) && inputs.Count >= Math.Max( 1, (int)n.A ) ) Send( node );
				break;
			case LevelLogicKind.Delay:
				_pending.Add( (n.A, node) );
				break;
			case LevelLogicKind.RandomDelay:
				_pending.Add( (Game.Random.Float( n.A, Math.Max( n.A, n.B ) ), node) );
				break;
			case LevelLogicKind.Pass:
				Send( node );
				break;
			case LevelLogicKind.Timeline:
				if ( input == StartEvent && !_playing.ContainsKey( n.Index ) ) Play( n.Index );
				break;
			case LevelLogicKind.Sound:
				if ( input == StartEvent ) PlaySound( node, n );
				else if ( input == StopEvent && _running.Remove( node, out var speaker ) && speaker.IsValid() ) speaker.Destroy();
				break;
			case LevelLogicKind.Effect:
				if ( input == StartEvent ) PlayEffect( node, n );
				else if ( input == StopEvent && _running.Remove( node, out var running ) && running.IsValid() ) running.Destroy();
				break;
			case LevelLogicKind.Bool:
				bool was = BoolOf( node ), now = input switch { SetTrueEvent => true, SetFalseEvent => false, _ => was };
				_bools[node] = now;
				if ( now != was )
				{
					foreach ( var compare in _compares[node] )
						if ( ((int)_graph.Nodes[compare].B & 2) != 0 ) Compare( compare );
					for ( int s = 0; s < _graph.Switches.Count; s++ )
						if ( _graph.Switches[s] is { ByLogic: true } sw && sw.Bool == node ) Apply( s, now != sw.Invert );
				}
				break;
			case LevelLogicKind.CompareBool:
				if ( input == InEvent ) Compare( node );
				break;
			case LevelLogicKind.Spawn:
				if ( input is SpawnEvent or UnspawnEvent ) Apply( n.Index, input == SpawnEvent );
				break;
			case LevelLogicKind.Animation:
				if ( input == StartEvent ) foreach ( var a in _started[n.Index] ) if ( a.IsValid() ) a.Play();
				break;
			case LevelLogicKind.Teleport:
				if ( input == TeleportEvent ) Teleport( n );
				break;
			case LevelLogicKind.EventSwitch:
				if ( input == ResetEvent ) { _steps.Remove( node ); break; }
				if ( input != InEvent ) break;
				int step = _steps.GetValueOrDefault( node );
				if ( n.B != 0 ) _steps[node] = (step + 1) % Math.Max( 1, (int)n.A );
				Send( node, LevelReader.IdOf( $"Out{step}" ) );
				break;
		}
	}

	readonly Dictionary<GameObject, RealTimeSince> _teleported = new();

	// Each machine moves its own players. Areas often teleport both ways at once, so whoever just arrived stays.
	void Teleport( LevelLogicNode n )
	{
		var from = FrostbiteLevelLoader.ToTransform( n.Transform ).WithScale( 1 );
		var to = FrostbiteLevelLoader.ToTransform( n.Target ).WithScale( 1 );
		// Local X/Y/Z are Frostbite's forward/right/up.
		var half = new Vector3( n.Extents.z, n.Extents.x, n.Extents.y ) * FrostbiteModelLoader.Scale;
		foreach ( var player in Scene.GetAllComponents<PlayerController>().ToList() )
		{
			var go = player.GameObject;
			if ( go.IsProxy || _teleported.TryGetValue( go, out var since ) && since < 1 ) continue;
			var local = from.PointToLocal( go.WorldPosition );
			if ( MathF.Abs( local.x ) > half.x || MathF.Abs( local.y ) > half.y || MathF.Abs( local.z ) > half.z ) continue;
			var turn = to.Rotation * from.Rotation.Inverse;
			go.WorldPosition = to.PointToWorld( local );
			player.EyeAngles = (turn * player.EyeAngles.ToRotation()).Angles();
			_teleported[go] = 0;
		}
	}

	// Sets a prompt off as a player using it would.
	internal void Interact( int node )
	{
		if ( Key is not null ) RequestInteract( Key, node );
	}

	[Rpc.Host]
	static void RequestInteract( string key, int node )
	{
		if ( Find( key ) is { _graph: { } graph } && node >= 0 && node < graph.Nodes.Count && graph.Nodes[node].Kind == LevelLogicKind.Interaction )
			BroadcastInteract( key, node );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void BroadcastInteract( string key, int node ) => Find( key )?.Send( node, InteractionEvent );

	// Whether a prompt's use would start anything that isn't already playing.
	internal bool CanInteract( int node ) =>
		_graph is not null && _graph.Edges[node].All( e => _graph.Nodes[e.To] is not { Kind: LevelLogicKind.Timeline } t || !_playing.ContainsKey( t.Index ) );

	// The order timelines were last started in: later is larger, never started is -1.
	public int StartOrder( int timeline ) => _startedAt.GetValueOrDefault( timeline, -1 );

	const int StartEvent = 230748069, StopEvent = 2089401213;
	const int SetTrueEvent = -1541066415, SetFalseEvent = 668205626, InEvent = 5862146, OnTrueEvent = -1433512622, OnFalseEvent = -81881639;
	const int SpawnEvent = -763641474, UnspawnEvent = 569636471;
	const int TeleportEvent = -1799726556, InteractionEvent = -1447021378, ResetEvent = 229946160;
	readonly Dictionary<int, int> _steps = new();

	readonly HashSet<int> _looping = new();

	// Starts a timeline that starts itself with nothing to switch it on, a light's flicker say, looping it if it loops.
	// Only those driving shader values: the level's other self-starting timelines are left to what already plays them.
	void StartOwn( int timeline )
	{
		if ( _graph is null || timeline < 0 || timeline >= _graph.Timelines.Count ) return;
		var t = _graph.Timelines[timeline];
		if ( !t.AutoStart || t.Switch >= 0 || _playing.ContainsKey( timeline ) ) return;
		if ( t.Looping ) _looping.Add( timeline );
		Play( timeline );
	}

	void Play( int timeline )
	{
		_playing[timeline] = (0, -1);
		_finished.Remove( timeline );
		_startedAt[timeline] = ++_starts;
		if ( NodeOf( timeline ) is >= 0 and var node ) Send( node, LevelReader.StartedEvent );
	}

	protected override void OnUpdate()
	{
		if ( _graph is null ) return;
		for ( int i = _pending.Count - 1; i >= 0; i-- )
		{
			if ( !_pending[i].When ) continue;
			int node = _pending[i].Node;
			_pending.RemoveAt( i );
			Send( node );
		}

		foreach ( var (index, (since, last)) in _playing.ToList() )
		{
			var timeline = _graph.Timelines[index];
			float t = MathF.Min( since, timeline.Length );
			int node = NodeOf( index );
			foreach ( var (time, ev) in timeline.Events )
				if ( time > last && time <= t && node >= 0 ) Send( node, ev );
			for ( int s = 0; s < _graph.Switches.Count; s++ )
				if ( _graph.Switches[s].Timeline == index ) Apply( s, timeline.Bools[_graph.Switches[s].Track].At( t ) );
			foreach ( var d in _animated.Keys )
				if ( _graph.Drivers[d].Timeline == index ) Drive( d, t );
			if ( t >= timeline.Length && _looping.Contains( index ) && timeline.Length > 0 )
			{
				_playing[index] = (0, -1);
				continue;
			}
			if ( t >= timeline.Length )
			{
				_playing.Remove( index );
				_finished.Add( index );
				if ( node >= 0 ) Send( node, LevelReader.FinishedEvent );
			}
			else _playing[index] = (since, t);
		}
	}

	readonly Dictionary<int, int> _timelineNode = new();

	int NodeOf( int timeline ) => _timelineNode.TryGetValue( timeline, out var node ) ? node : -1;

	void Apply( int sw, bool on )
	{
		bool known = _switchState.TryGetValue( sw, out var was );
		if ( known && was == on ) return;
		_switchState[sw] = on;
		// Compares watching the switch: a prefab enabled by a timeline starting its own logic, say.
		if ( known )
			foreach ( var compare in _switchCompares[sw] )
				if ( ((int)_graph.Nodes[compare].B & 2) != 0 ) Send( compare, on ? OnTrueEvent : OnFalseEvent );
		if ( _enabled.TryGetValue( sw, out var enabled ) )
			foreach ( var s in enabled ) if ( s.IsValid() ) s.SetEnabled( on );
		if ( _visible.TryGetValue( sw, out var visible ) )
			foreach ( var s in visible ) if ( s.IsValid() ) s.SetVisible( on );
		if ( !on ) return;
		for ( int i = 0; i < _graph.Timelines.Count; i++ )
			if ( _graph.Timelines[i] is { AutoStart: true } t && t.Switch == sw && !_playing.ContainsKey( i ) ) Play( i );
	}

	void PlaySound( int node, LevelLogicNode n )
	{
		if ( !_graph.Sounds.TryGetValue( node, out var path ) ) return;
		// One the logic can stop is a loop, music or a hum, heard where it plays until it's stopped.
		if ( _stoppable.Contains( node ) )
		{
			if ( _running.TryGetValue( node, out var already ) && already.IsValid() ) return;
			var go = new GameObject( true, "Logic Sound" );
			go.Flags |= GameObjectFlags.NotSaved;
			go.WorldPosition = FrostbiteModelLoader.ConvertPosition( n.Position );
			go.AddComponent<FrostbiteSpotSound>().Sound = path;
			_running[node] = go;
			return;
		}
		if ( _settingUp || SoundFile.Load( path ) is not { } file ) return;
		var handle = Sandbox.Sound.PlayFile( file, 1, 1, 0, 0 );
		if ( handle.IsValid() ) { handle.Position = FrostbiteModelLoader.ConvertPosition( n.Position ); handle.Distance = 40000; }
	}

	// An effect the logic starts: once, or until it's stopped if anything can stop it.
	void PlayEffect( int node, LevelLogicNode n )
	{
		bool lasting = _stoppable.Contains( node );
		if ( lasting && _running.TryGetValue( node, out var already ) && already.IsValid() ) return;
		var go = new GameObject( true, "Logic Effect" );
		go.Flags |= GameObjectFlags.NotSaved;
		go.WorldTransform = FrostbiteLevelLoader.ToTransform( n.Transform );
		var effect = go.AddComponent<FrostbiteEffect>( false );
		effect.Mount = Mount;
		effect.Effect = n.Asset;
		effect.OneShot = !lasting;
		effect.Enabled = true;
		if ( lasting ) _running[node] = go;
	}
}

public sealed class FrostbiteAnimated : Component
{
	[Property] public int Driver { get; set; } = -1;
	[Property] public int Animation { get; set; } = -1;

	/// <summary>
	/// Loops from the start by itself; the level's logic never starts it.
	/// </summary>
	[Property] public bool Loops { get; set; }

	float _time;

	protected override void OnStart()
	{
		SetTime( _time );
		if ( !Loops || Components.Get<SkinnedModelRenderer>() is not { Model: not null } renderer ) return;
		var seq = renderer.Sequence;
		seq.Looping = true;
		// From a random point, so copies of one prop don't move in lockstep.
		if ( seq.Duration > 0 ) seq.Time = Game.Random.Float( 0, seq.Duration );
		seq.PlaybackRate = 1;
	}

	internal void Play()
	{
		SetTime( 0 );
		if ( Components.Get<SkinnedModelRenderer>() is { Model: not null } renderer ) renderer.Sequence.PlaybackRate = 1;
	}

	internal void SetTime( float seconds )
	{
		_time = seconds;
		if ( Components.Get<SkinnedModelRenderer>() is not { } renderer || renderer.Model is null ) return;
		var seq = renderer.Sequence;
		if ( seq.Name != FrostbiteModelLoader.PieceClipName )
		{
			seq.Name = FrostbiteModelLoader.PieceClipName;
			seq.Looping = false;
			seq.Blending = false;
		}
		seq.PlaybackRate = 0;
		seq.Time = Math.Clamp( seconds, 0, MathF.Max( seq.Duration, 0 ) );
	}
}

public sealed class FrostbiteSwitched : Component
{
	[Property] public int Enabled { get; set; } = -1;
	[Property] public int Visible { get; set; } = -1;

	bool _enabled = true, _visible = true;

	internal void SetEnabled( bool on ) { _enabled = on; Refresh(); }
	internal void SetVisible( bool on ) { _visible = on; Refresh(); }

	void Refresh()
	{
		foreach ( var r in Components.GetAll<ModelRenderer>( FindMode.EverythingInSelf ) ) r.Enabled = _enabled && _visible;
		foreach ( var c in Components.GetAll<Collider>( FindMode.EverythingInSelf ) ) c.Enabled = _enabled;
		foreach ( var w in Components.GetAll<WaterBody>( FindMode.EverythingInSelf ) ) w.Enabled = _enabled && _visible;
		foreach ( var l in Components.GetAll<Light>( FindMode.EverythingInSelf ) ) l.Enabled = _enabled && _visible;
		foreach ( var g in Components.GetAll<FrostbiteGlass>( FindMode.EverythingInDescendants ) ) g.Switch( _enabled && _visible );
	}
}

public sealed class FrostbiteBreakable : Component, Component.IDamageable
{
	/// <summary>
	/// Names it the same on every player's machine.
	/// </summary>
	[Property] public string Key { get; set; }

	[Property] public float Health { get; set; } = 100;
	[Property] public int Node { get; set; }
	[Property] public int Event { get; set; }
	[Property] public int Index { get; set; } = -1;

	float _damage;
	bool _broken;

	public bool Broken => _broken;

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !_broken && Key is not null ) RequestDamage( Key, damage.Damage );
	}

	static FrostbiteBreakable Find( string key ) => Game.ActiveScene?.GetAllComponents<FrostbiteBreakable>().FirstOrDefault( b => b.Key == key );

	[Rpc.Host]
	static void RequestDamage( string key, float amount )
	{
		if ( Find( key ) is not { _broken: false } part ) return;
		part._damage += amount;
		if ( part._damage >= part.Health ) BroadcastBreak( key );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void BroadcastBreak( string key ) => FrostbiteStreaming.Tell( () => Find( key ), part => part.Break() );

	internal void Restore()
	{
		_broken = false;
		_damage = 0;
		foreach ( var r in Components.GetAll<ModelRenderer>( FindMode.EverythingInSelf ) ) r.Enabled = true;
		foreach ( var c in Components.GetAll<Collider>( FindMode.EverythingInSelf ) ) c.Enabled = true;
		foreach ( var g in Components.GetAll<FrostbiteGlass>( FindMode.EverythingInDescendants ) ) g.Switch( true );
	}

	internal void Break()
	{
		if ( _broken ) return;
		_broken = true;
		foreach ( var r in Components.GetAll<ModelRenderer>( FindMode.EverythingInSelf ) ) r.Enabled = false;
		foreach ( var c in Components.GetAll<Collider>( FindMode.EverythingInSelf ) ) c.Enabled = false;
		foreach ( var g in Components.GetAll<FrostbiteGlass>( FindMode.EverythingInDescendants ) ) g.Switch( false );
		Components.GetInAncestors<FrostbiteLogic>()?.Broke( Node, Event );
	}
}

/// <summary>
/// A prompt in the level's logic, like a lift's call button.
/// </summary>
public sealed class FrostbiteLogicButton : Component, Component.IPressable
{
	[Property] public int Node { get; set; } = -1;
	[Property] public string Text { get; set; } = "Use";

	FrostbiteLogic Logic => Components.GetInAncestors<FrostbiteLogic>();

	bool IPressable.CanPress( IPressable.Event e ) => Logic is { } logic && logic.CanInteract( Node );

	bool IPressable.Press( IPressable.Event e )
	{
		Logic?.Interact( Node );
		return true;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => new IPressable.Tooltip( Text, "touch_app", null );
}
