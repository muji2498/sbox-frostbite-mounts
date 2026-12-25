using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Levels;


public enum LevelLogicKind
{
	// Fires once every one of its inputs has (A: how many).
	AndGate,
	// Fires A seconds after it's started.
	Delay,
	// Fires between A and B seconds after it's started.
	RandomDelay,
	// Fires as soon as it's reached.
	Pass,
	// Plays Timelines[Index] when started.
	Timeline,
	// Plays the sound Asset at Position.
	Sound,
	// Plays the effect Asset at Transform.
	Effect,
	// A static model group: its instances' events, fired when one breaks.
	Group,
	// A console command the game's developers set things off with (Asset: its name).
	Command,
	// A bool set true and false by events (A: 1 if it starts true).
	Bool,
	// Sends OnTrue or OnFalse by a bool: Index's, or switch Switch's, else its own (A). B bit 1: also at level start; bit 2: as the bool changes.
	CompareBool,
	// A reference the logic spawns and unspawns; its meshes are switch Index.
	Spawn,
	// A piece's clip, played when it's started (Index: its Animations entry).
	Animation,
	// A prompt players use (Asset: its text id, A: how near they must be), sending OnInteraction.
	Interaction,
	// On Teleport, moves what's in the box at Transform (half size Extents) to the same place in the box at Target.
	Teleport,
	// Each In sends its next output, Out0 to Out{A - 1}; B is 1 if it steps on by itself.
	EventSwitch,
}

public sealed record LevelLogicNode( LevelLogicKind Kind, float A = 0, float B = 0, int Index = -1, string Asset = null, Matrix Transform = default,
	Matrix Target = default, Vector3 Extents = default, int Switch = -1 )
{
	public Vector3 Position => Transform.Translation;
}

public readonly record struct LevelLogicEdge( int From, int Event, int To, int Input );

public sealed record LevelBoolTrack( int Id, float[] Times, bool[] Values )
{
	public bool At( float time )
	{
		bool value = Values.Length > 0 && Values[0];
		for ( int i = 0; i < Times.Length && Times[i] <= time; i++ ) value = Values[i];
		return value;
	}
}

public sealed record LevelFloatTrack( int Id, float[] Times, float[] Values )
{
	public float At( float time )
	{
		if ( Values.Length == 0 ) return 0;
		if ( time <= Times[0] ) return Values[0];
		for ( int i = 1; i < Times.Length; i++ )
			if ( time < Times[i] )
			{
				float span = Times[i] - Times[i - 1];
				return span <= 0 ? Values[i] : Values[i - 1] + (Values[i] - Values[i - 1]) * (time - Times[i - 1]) / span;
			}
		return Values[^1];
	}
}

public sealed record LevelVectorTrack( int Id, float[] Times, Vector4[] Values, bool Step )
{
	public Vector4 At( float time )
	{
		if ( Values.Length == 0 ) return Vector4.Zero;
		if ( time <= Times[0] ) return Values[0];
		for ( int i = 1; i < Times.Length; i++ )
			if ( time < Times[i] )
			{
				if ( Step ) return Values[i - 1];
				float span = Times[i] - Times[i - 1];
				return span <= 0 ? Values[i] : Vector4.Lerp( Values[i - 1], Values[i], (time - Times[i - 1]) / span, false );
			}
		return Values[^1];
	}
}

public readonly record struct LevelShaderValue( int Timeline, int Track, uint Handle, Vector4 Rest );

public readonly record struct LevelDriver( int Timeline, int Track )
{
	public float At( LevelTimeline timeline, float time ) => Track < 0 ? time : timeline.Floats[Track].At( time );
}

public readonly record struct LevelAnimation( int Driver, bool Looping, string Set = null, bool AutoStart = false );

public sealed record LevelTimeline( float Length, bool FirstFrame, bool AutoStart, int Switch, IReadOnlyList<(float Time, int Event)> Events, IReadOnlyList<LevelBoolTrack> Bools,
	string Name = null, IReadOnlyList<LevelFloatTrack> Floats = null, IReadOnlyList<LevelVectorTrack> Vectors = null, bool Looping = false );

// By a timeline's bool track; by the logic (Timeline -1): a spawn's (Track: 1 if on at the start), or a bool node's value (Bool, flipped by Invert).
public readonly record struct LevelSwitch( int Timeline, int Track, int Bool = -1, bool Invert = false )
{
	public bool ByLogic => Timeline < 0;
}

public readonly record struct LevelBreakable( int Node, int Event, float Health );

/// <summary>
/// Level logic: events, timelines and the things they drive.
/// </summary>
public sealed partial class LevelReader
{
	const int EnabledField = 2662400, StartEvent = 230748069;
	static readonly int VisibleField = FieldHash( "Visible" );
	public static readonly int FinishedEvent = FieldHash( "OnFinished" ), StartedEvent = FieldHash( "OnStarted" );

	// An event's or field's id: its name hashed.
	public static int IdOf( string name ) => FieldHash( name );

	public List<LevelLogicNode> Logic { get; } = new();
	public List<LevelLogicEdge> LogicEdges { get; } = new();
	public List<LevelTimeline> Timelines { get; } = new();
	public List<LevelSwitch> Switches { get; } = new();
	public List<LevelBreakable> Breakables { get; } = new();
	public List<LevelDriver> Drivers { get; } = new();
	public List<LevelAnimation> Animations { get; } = new();
	public List<LevelShaderValue> ShaderValues { get; } = new();
	int[] _shaderValues;
	// The object variation the reference being read places its meshes with: its asset's name hash, 0 for none.
	uint _variation;
	readonly Dictionary<Guid, uint> _variationHashes = new();
	readonly Dictionary<EbxObject, int[]> _refShaderValues = new( ReferenceEqualityComparer.Instance );

	// Bindings at or past this are float drivers, not switches.
	const int DriverBase = 1 << 24;

	const int ExternalTimeField = -2132289043, CurrentTimeField = -1527071975;
	int _animation = -1;
	readonly Dictionary<EbxObject, int> _animationOf = new( ReferenceEqualityComparer.Instance );
	readonly Dictionary<EbxObject, int> _refAnimation = new( ReferenceEqualityComparer.Instance );

	public static int FieldHash( string s )
	{
		uint h = 5381;
		foreach ( var c in s ) h = (h * 33) ^ c;
		return unchecked((int)h);
	}

	string _path = "";
	Dictionary<int, int> _bindings = new();
	readonly Dictionary<EbxObject, Dictionary<int, int>> _refBindings = new( ReferenceEqualityComparer.Instance );
	int _enabledSwitch = -1, _visibleSwitch = -1;

	readonly Dictionary<string, int> _nodeOf = new();
	readonly Dictionary<Guid, (string Path, Matrix World, EbxObject Root)> _partitionPlace = new();
	readonly List<(object Source, int SourceEvent, object Target, int TargetEvent)> _rawEdges = new();

	// Embedded objects have no instance guid, so they're keyed by identity.
	string IdOf( EbxObject o )
	{
		// An exported object by its guid, the same however its partition was reached.
		if ( o.InstanceGuid != Guid.Empty ) return o.InstanceGuid.ToString( "N" );
		if ( _ids.TryGetValue( o, out var id ) ) return id;
		return _ids[o] = _ids.Count.ToString();
	}

	readonly Dictionary<EbxObject, string> _ids = new( ReferenceEqualityComparer.Instance );
	readonly Dictionary<EbxObject, int> _animationDriver = new( ReferenceEqualityComparer.Instance );

	static bool IsReference( EbxObject o ) => o.Type is "ReferenceObjectData" or "SpatialReferenceObjectData" or "WorldPartReferenceObjectData" or "SubWorldReferenceObjectData";

	void Enter( EbxObject reference, Action read, Guid file = default )
	{
		var (path, enabled, visible, animation, shaderValues, variation) = (_path, _enabledSwitch, _visibleSwitch, _animation, _shaderValues, _variation);
		if ( VariationOf( reference ) is { } own ) _variation = own;
		if ( _refAnimation.TryGetValue( reference, out var a ) ) _animation = a;
		if ( _refShaderValues.TryGetValue( reference, out var sv ) ) _shaderValues = sv;
		var bindings = _refBindings.GetValueOrDefault( reference );
		if ( bindings is not null )
		{
			if ( bindings.TryGetValue( EnabledField, out var e ) && e < DriverBase ) _enabledSwitch = e;
			if ( bindings.TryGetValue( VisibleField, out var v ) && v < DriverBase ) _visibleSwitch = v;
		}
		_path = $"{path}/{IdOf( reference )}";
		if ( _spawnObjects.Contains( reference ) || _spawnGuids.Contains( (file, reference.InstanceGuid) ) ) _enabledSwitch = SpawnSwitch( _path );
		_nextBindings = bindings;
		_nextValues = _refValues.TryGetValue( reference, out var values ) ? new( values ) : null;
		if ( _externalValues.TryGetValue( (file, reference.InstanceGuid), out var external ) )
			foreach ( var (id, value) in external ) (_nextValues ??= new())[id] = value;
		try { read(); }
		finally { (_path, _enabledSwitch, _visibleSwitch, _animation, _shaderValues, _variation) = (path, enabled, visible, animation, shaderValues, variation); _nextBindings = null; _nextValues = null; }
	}

	uint? VariationOf( EbxObject reference )
	{
		if ( reference["ObjectVariation"] is not EbxPointer { External: { } external } ) return null;
		if ( _variationHashes.TryGetValue( external.FileGuid, out var known ) ) return known;
		uint hash = 0;
		try
		{
			if ( _db.ResolveFileGuid( external.FileGuid, "" ) is { } name && _db.GetPartition( name )?.Root is { } variation )
				hash = unchecked((uint)ToInt( variation["NameHash"] ));
		}
		catch { }
		return _variationHashes[external.FileGuid] = hash;
	}

	Dictionary<int, int> _nextBindings;

	// A reference's own events (not passed into its prefab).
	const int SpawnEvent = -763641474, UnspawnEvent = 569636471;

	readonly HashSet<EbxObject> _spawnObjects = new( ReferenceEqualityComparer.Instance );
	readonly HashSet<(Guid File, Guid Instance)> _spawnGuids = new();
	readonly Dictionary<string, int> _spawnAt = new();

	int SpawnSwitch( string key )
	{
		if ( !_spawnAt.TryGetValue( key, out var node ) )
		{
			Switches.Add( new LevelSwitch( -1, -1 ) );
			Logic.Add( new LevelLogicNode( LevelLogicKind.Spawn, Index: Switches.Count - 1 ) );
			_spawnAt[key] = node = Logic.Count - 1;
		}
		return Logic[node].Index;
	}

	// Bools into compare bools, straight or through prefab interfaces.
	readonly List<(object Source, int SourceField, object Target, int TargetField)> _boolProps = new();

	const int CompareBoolField = 2088812747, BoolOutField = 193453899;

	Dictionary<int, int> ReadLogic( EbxPartition partition, EbxObject world, Matrix parent )
	{
		var outer = _bindings;
		_bindings = _nextBindings ?? new();
		_nextBindings = null;
		_logicWorld = world;
		if ( ReferenceEquals( partition.Root, world ) ) _partitionPlace.TryAdd( partition.FileGuid, (_path, parent, world) );
		var iface = Deref( world["Interface"] );

		// This instance's: a prefab's entities are shared by its instances.
		var shaderValueOf = new Dictionary<EbxObject, int>( ReferenceEqualityComparer.Instance );
		foreach ( var c in world.GetArray( "PropertyConnections" ).Select( Deref ) )
		{
			if ( c is null || Deref( c["Target"] ) is not { Type: "ShaderParameterEntityData" } param
				|| Deref( c["Source"] ) is not { Type: "SequenceEntityData" or "SyncedSequenceEntityData" } sequence ) continue;
			KeyOf( sequence, null, _path, parent );
			int timeline = TimelineOf( sequence, _path );
			int field = ToInt( c["SourceFieldId"] );
			int track = Timelines[timeline].Vectors?.ToList().FindIndex( t => t.Id == field ) ?? -1;
			if ( track < 0 ) continue;
			var rest = Deref( param["VecParam"] ) is { } v ? Vec4( v ) : Vector4.Zero;
			ShaderValues.Add( new LevelShaderValue( timeline, track, Convert.ToUInt32( param["ParameterHandle"] ), rest ) );
			shaderValueOf[param] = ShaderValues.Count - 1;
		}

		foreach ( var c in world.GetArray( "PropertyConnections" ).Select( Deref ) )
		{
			if ( c is null || Deref( c["Target"] ) is not { } target ) continue;
			bool animation = target.Type == "ModelAnimationEntityData";
			if ( !IsReference( target ) && !animation ) continue;
			var source = Deref( c["Source"] );
			int field = ToInt( c["SourceFieldId"] );
			int? binding = source is null ? null
				: ReferenceEquals( source, iface ) ? (_bindings.TryGetValue( field, out var b ) ? b : null)
				: source.Type is "SequenceEntityData" or "SyncedSequenceEntityData" ? SwitchOf( source, field, parent ) : null;
			if ( binding is not { } sw ) continue;
			if ( animation )
			{
				if ( ToInt( c["TargetFieldId"] ) == ExternalTimeField && sw >= DriverBase ) _animationDriver[target] = sw - DriverBase;
				continue;
			}
			if ( !_refBindings.TryGetValue( target, out var map ) ) _refBindings[target] = map = new();
			map[ToInt( c["TargetFieldId"] )] = sw;
		}

		var linked = new Dictionary<EbxObject, List<int>>( ReferenceEqualityComparer.Instance );
		foreach ( var c in world.GetArray( "LinkConnections" ).Select( Deref ) )
		{
			if ( c is null || Deref( c["Target"] ) is not { Type: "ShaderParameterEntityData" } param || !shaderValueOf.TryGetValue( param, out int value )
				|| Deref( c["Source"] ) is not { } placed || !IsReference( placed ) ) continue;
			(linked.TryGetValue( placed, out var list ) ? list : linked[placed] = new()).Add( value );
		}
		foreach ( var (placed, values) in linked ) _refShaderValues[placed] = values.ToArray();

		foreach ( var c in world.GetArray( "LinkConnections" ).Select( Deref ) )
		{
			if ( c is null || Deref( c["Source"] ) is not { Type: "ModelAnimationEntityData" } anim || Deref( c["Target"] ) is not { } placed || !IsReference( placed ) ) continue;
			var set = anim["AnimationSet"] is EbxPointer { External: { } external } ? _db.ResolveFileGuid( external.FileGuid, "" ) : null;
			Animations.Add( new LevelAnimation( _animationDriver.TryGetValue( anim, out var d ) ? d : -1, anim.Get( "Looping", false ), set ) );
			_refAnimation[placed] = Animations.Count - 1;
			_animationOf[anim] = Animations.Count - 1;
		}

		foreach ( var c in world.GetArray( "PropertyConnections" ).Select( Deref ) )
		{
			if ( c is null ) continue;
			var from = Deref( c["Source"] );
			var to = Deref( c["Target"] );
			bool sequence = from?.Type is "SequenceEntityData" or "SyncedSequenceEntityData";
			bool boolSource = from?.Type is "SyncedBoolEntityData" or "BoolEntityData" || sequence || ReferenceEquals( from, iface ) || c["Source"] is EbxPointer { External: not null };
			bool boolTarget = (to?.Type == "CompareBoolEntityData" && ToInt( c["TargetFieldId"] ) == CompareBoolField) || (to is not null && IsReference( to ))
				|| c["Target"] is EbxPointer { External: not null };
			if ( !boolSource || !boolTarget ) continue;
			// A sequence's bool track is a switch.
			object source = !sequence ? Endpoint( c["Source"], iface, parent )
				: SwitchOf( from, ToInt( c["SourceFieldId"] ), parent ) is int sw && sw < DriverBase ? $"{SwitchFeed}{sw}" : null;
			var target = Endpoint( c["Target"], iface, parent );
			if ( source is not null && target is not null ) _boolProps.Add( (source, ToInt( c["SourceFieldId"] ), target, ToInt( c["TargetFieldId"] )) );
		}

		foreach ( var c in world.GetArray( "EventConnections" ).Select( Deref ) )
		{
			if ( c is null ) continue;
			// Known before it's read: another layer's are read after the level's root.
			if ( EventId( c, "TargetEvent" ) is SpawnEvent or UnspawnEvent )
			{
				if ( EventId( c, "TargetEvent" ) == SpawnEvent ) KeepWait( c );
				if ( Deref( c["Target"] ) is { } spawned && IsReference( spawned ) ) _spawnObjects.Add( spawned );
				else if ( c["Target"] is EbxPointer { External: { } x } ) _spawnGuids.Add( (x.FileGuid, x.ClassGuid) );
			}
			var source = Endpoint( c["Source"], iface, parent );
			var target = Endpoint( c["Target"], iface, parent );
			if ( source is not null && target is not null ) _rawEdges.Add( (source, EventId( c, "SourceEvent" ), target, EventId( c, "TargetEvent" )) );
		}
		KeepFadeConnections( world, parent );
		KeepProximities( world, parent );
		return outer;
	}

	// A node's key, a port's (events pass through, outside and inside meeting at the same key), or an object in another partition, for later.
	object Endpoint( object value, EbxObject iface, Matrix parent )
	{
		if ( value is EbxPointer { External: { } x } ) return x;
		return Deref( value ) is { } o ? KeyOf( o, iface, _path, parent ) : null;
	}

	string KeyOf( EbxObject o, EbxObject iface, string path, Matrix parent )
	{
		if ( ReferenceEquals( o, iface ) ) return path;
		var key = $"{path}/{IdOf( o )}";
		if ( _nodeOf.ContainsKey( key ) ) return key;
		LevelLogicNode node = o.Type switch
		{
			"EventAndGateEntityData" => new( LevelLogicKind.AndGate, ToInt( o["EventCount"] ) ),
			"DelayEntityData" => new( LevelLogicKind.Delay, Convert.ToSingle( o["Delay"] ?? 0f ) ),
			"RandomDelayEntityData" => new( LevelLogicKind.RandomDelay, Convert.ToSingle( o["MinDelay"] ?? 0f ), Convert.ToSingle( o["MaxDelay"] ?? 0f ) ),
			"EventSplitterEntityData" => new( LevelLogicKind.Pass ),
			"SequenceEntityData" or "SyncedSequenceEntityData" => new( LevelLogicKind.Timeline, Index: TimelineOf( o, path ) ),
			"SoundEntityData" when SoundName( o ) is { } sound => new( LevelLogicKind.Sound, Asset: sound, Transform: SoundPlace( o, parent ) ),
			"EffectReferenceObjectData" when o["Blueprint"] is EbxPointer { External: { } fx } && _db.ResolveFileGuid( fx.FileGuid, "" ) is { } effect =>
				new( LevelLogicKind.Effect, Asset: effect, Transform: Transform( o ) * parent ),
			"StaticModelGroupEntityData" => new( LevelLogicKind.Group ),
			"ConsoleCommandTriggerEntityData" => new( LevelLogicKind.Command, Asset: o["CommandName"] as string ),
			"GameInteractionEntityData" when !IsDoorPrompt( o ) => new( LevelLogicKind.Interaction, o.Get( "UseWithinRadius", 1.5f ), Asset: o["InteractionSid"] as string,
				Transform: (o.GetObject( "Transform" ) is { } it ? ToMatrix( it ) : Matrix.Identity) * parent ),
			"TeleportAreaEntityData" => TeleportOf( o, parent ),
			"EventSwitchEntityData" => new( LevelLogicKind.EventSwitch, ToInt( o["OutEvents"] ), o.Get( "AutoIncrement", false ) ? 1 : 0 ),
			"ModelAnimationEntityData" when _animationOf.TryGetValue( o, out var played ) && Animations[played].Driver < 0 => new( LevelLogicKind.Animation, Index: played ),
			"SyncedBoolEntityData" or "BoolEntityData" => new( LevelLogicKind.Bool, (o["In"] ?? o["DefaultValue"]) is true ? 1 : 0 ),
			"CompareBoolEntityData" => new( LevelLogicKind.CompareBool, o.Get( "Bool", false ) ? 1 : 0,
				(o.Get( "TriggerOnStart", false ) ? 1 : 0) | (o.Get( "TriggerOnPropertyChange", false ) ? 2 : 0) ),
			_ => null,
		};
		if ( node is not null )
		{
			_nodeOf[key] = Logic.Count;
			Logic.Add( node );
		}
		return key;
	}

	// A sequence's timeline, one per placed instance: the path tells instances of a prefab apart.
	int TimelineOf( EbxObject sequence, string path )
	{
		var key = $"{path}/{IdOf( sequence )}";
		if ( _timelineByKey.TryGetValue( key, out var known ) ) return known;

		var events = sequence.GetArray( "Events" ).Select( Deref ).Where( e => e is not null )
			.Select( e => (Time: ToInt( e["Time"] ) / 1000f, Event: EventId( e, "Event" )) ).OrderBy( e => e.Time ).ToList();
		var bools = new List<LevelBoolTrack>();
		var floats = new List<LevelFloatTrack>();
		var vectors = new List<LevelVectorTrack>();
		foreach ( var track in sequence.GetArray( "PropertyTracks" ).Select( Deref ) )
		{
			if ( track?.Type is not ("BoolPropertyTrackData" or "FloatPropertyTrackData" or "Vec4PropertyTrackData") ) continue;
			var times = (track["Times"] as IEnumerable<object> ?? Array.Empty<object>()).Select( t => Convert.ToSingle( t ) / 1000f ).ToArray();
			var values = track["Values"] as IEnumerable<object> ?? Array.Empty<object>();
			if ( track.Type == "BoolPropertyTrackData" ) bools.Add( new LevelBoolTrack( ToInt( track["Id"] ), times, values.Select( v => v is true ).ToArray() ) );
			else if ( track.Type == "FloatPropertyTrackData" ) floats.Add( new LevelFloatTrack( ToInt( track["Id"] ), times, values.Select( v => Convert.ToSingle( v ) ).ToArray() ) );
			// InterpolationType 0 holds each key.
			else vectors.Add( new LevelVectorTrack( ToInt( track["Id"] ), times, values.Select( v => Deref( v ) is { } o ? Vec4( o ) : Vector4.Zero ).ToArray(),
				ToInt( track["InterpolationType"] ) == 0 ) );
		}
		Timelines.Add( new LevelTimeline( ToInt( sequence["SequenceLength"] ) / 1000f, sequence.Get( "AutoPlayFirstFrame", false ),
			sequence.Get( "AutoStart", false ), _enabledSwitch, events, bools, _blueprint, floats, vectors, sequence.Get( "Looping", false ) ) );
		return _timelineByKey[key] = Timelines.Count - 1;
	}

	readonly Dictionary<string, int> _timelineByKey = new();

	static Vector4 Vec4( EbxObject v ) => new( v.Get( "x", 0f ), v.Get( "y", 0f ), v.Get( "z", 0f ), v.Get( "w", 0f ) );
	string _blueprint;

	// The switch a sequence's bool output is, or DriverBase + the driver its float output is.
	int? SwitchOf( EbxObject sequence, int field, Matrix parent )
	{
		KeyOf( sequence, null, _path, parent );
		int timeline = TimelineOf( sequence, _path );
		int track = Timelines[timeline].Bools.ToList().FindIndex( t => t.Id == field );
		if ( track < 0 )
		{
			int ft = Timelines[timeline].Floats?.ToList().FindIndex( t => t.Id == field ) ?? -1;
			if ( ft < 0 && field != CurrentTimeField ) return null;
			var driver = new LevelDriver( timeline, ft );
			int di = Drivers.IndexOf( driver );
			if ( di < 0 ) { Drivers.Add( driver ); di = Drivers.Count - 1; }
			return DriverBase + di;
		}
		var sw = new LevelSwitch( timeline, track );
		int index = Switches.IndexOf( sw );
		if ( index >= 0 ) return index;
		Switches.Add( sw );
		return Switches.Count - 1;
	}

	Func<int, int, int> BreakablesOf( EbxObject group, EbxObject world, List<EbxObject> members )
	{
		var events = world?.GetArray( "EventConnections" ).Select( Deref ).Where( c => c is not null && ReferenceEquals( Deref( c["Source"] ), group ) )
			.Select( c => EventId( c, "SourceEvent" ) ).ToHashSet() ?? new();
		if ( events.Count == 0 ) return ( _, _ ) => -1;

		string key = KeyOf( group, null, _path, Matrix.Identity );
		int node = _nodeOf[key];
		var health = new Dictionary<int, float>();
		return ( member, instance ) =>
		{
			int e = ((member + 1) * 4 + 1) | (instance << 13);
			if ( !events.Contains( e ) ) return -1;
			if ( !health.TryGetValue( member, out var h ) ) health[member] = h = HealthOf( members[member] );
			Breakables.Add( new LevelBreakable( node, e, h ) );
			return Breakables.Count - 1;
		};
	}

	float HealthOf( EbxObject member )
	{
		var blueprint = Resolve( member["MemberType"] )?.Root;
		var entity = Deref( blueprint?["Object"] );
		foreach ( var part in entity?.GetArray( "Components" ).Select( Deref ).Where( c => c?.Type == "PartComponentData" ) ?? Enumerable.Empty<EbxObject>() )
			if ( part.GetArray( "HealthStates" ).Select( Deref ).FirstOrDefault() is { } state ) return Convert.ToSingle( state["Health"] ?? 100f );
		return 100;
	}

	// An animation played once stays at its last frame. If nothing switches it off, it takes the switch of the switched mesh it hangs from.
	void HangFromMounts()
	{
		const float reach = 3;
		var switched = Meshes.Where( m => m.Enabled >= 0 ).ToList();
		for ( int i = 0; i < Meshes.Count; i++ )
		{
			var m = Meshes[i];
			if ( m.Enabled >= 0 || m.Visible >= 0 || m.Animation < 0 || Animations[m.Animation] is { Driver: >= 0 } or { AutoStart: true } ) continue;
			var at = m.Transform.Translation;
			var mount = switched.Where( o => (o.Transform.Translation - at).Length < reach )
				.OrderBy( o => (o.Transform.Translation - at).Length ).FirstOrDefault();
			if ( mount.Mesh is not null ) Meshes[i] = m with { Enabled = mount.Enabled };
		}
	}

	// Joins the logic up once every partition has been read.
	void ResolveLogic()
	{
		var outs = new Dictionary<string, List<(string Key, int Event)>>();
		foreach ( var (source, se, target, te) in _rawEdges )
		{
			var s = ResolveEnd( source );
			var t = ResolveEnd( target );
			if ( s is null || t is null ) continue;
			var from = $"{s}#{se}";
			if ( !outs.TryGetValue( from, out var list ) ) outs[from] = list = new();
			list.Add( (t, te) );
		}

		var edges = new HashSet<LevelLogicEdge>();
		foreach ( var (from, _) in outs.ToList() )
		{
			int hash = from.LastIndexOf( '#' );
			if ( !_nodeOf.TryGetValue( from[..hash], out var node ) ) continue;
			int ev = int.Parse( from[(hash + 1)..] );
			var seen = new HashSet<string> { from };
			var queue = new Queue<(string, int)>();
			queue.Enqueue( (from, 0) );
			while ( queue.Count > 0 )
			{
				var (port, depth) = queue.Dequeue();
				if ( depth > 16 || !outs.TryGetValue( port, out var targets ) ) continue;
				foreach ( var (key, te) in targets )
				{
					if ( _nodeOf.TryGetValue( key, out var to ) ) { edges.Add( new LevelLogicEdge( node, ev, to, te ) ); continue; }
					if ( te is SpawnEvent or UnspawnEvent && _spawnAt.TryGetValue( key, out var spawn ) ) { edges.Add( new LevelLogicEdge( node, ev, spawn, te ) ); continue; }
					var next = $"{key}#{te}";
					if ( seen.Add( next ) ) queue.Enqueue( (next, depth + 1) );
				}
			}
		}
		LogicEdges.AddRange( edges );

		var feeds = new Dictionary<string, string>();
		foreach ( var (source, sf, target, tf) in _boolProps )
		{
			if ( ResolveEnd( source ) is not { } s || ResolveEnd( target ) is not { } t ) continue;
			feeds[_nodeOf.ContainsKey( t ) ? t : $"{t}#{tf}"] = _nodeOf.ContainsKey( s ) ? s : $"{s}#{sf}";
		}
		foreach ( var (target, first) in feeds )
		{
			if ( !_nodeOf.TryGetValue( target, out var to ) || Logic[to].Kind != LevelLogicKind.CompareBool ) continue;
			var at = first;
			for ( int depth = 0; depth < 8 && at is not null && !_nodeOf.ContainsKey( at ) && !at.StartsWith( SwitchFeed ); depth++ ) at = feeds.GetValueOrDefault( at );
			if ( at is not null && _nodeOf.TryGetValue( at, out var from ) && Logic[from].Kind == LevelLogicKind.Bool ) Logic[to] = Logic[to] with { Index = from };
			else if ( at?.StartsWith( SwitchFeed ) == true && int.TryParse( at[SwitchFeed.Length..].Split( '#' )[0], out var sw ) ) Logic[to] = Logic[to] with { Switch = sw };
		}

		for ( int i = 0; i < Logic.Count; i++ )
			if ( Logic[i] is { Kind: LevelLogicKind.Spawn } spawn )
				Switches[spawn.Index] = Switches[spawn.Index] with { Track = SpawnedAtStart( i ) ? 1 : 0 };
	}

	// Not if everything that spawns it comes later: a timeline's event, or a compare bool's branch not taken at the start.
	bool SpawnedAtStart( int node )
	{
		var into = LogicEdges.Where( e => e.To == node && e.Input == SpawnEvent ).ToList();
		bool Later( LevelLogicEdge e )
		{
			var from = Logic[e.From];
			if ( from.Kind == LevelLogicKind.Timeline ) return true;
			if ( from is not { Kind: LevelLogicKind.CompareBool, Index: >= 0 } compare || ((int)compare.B & 1) == 0 ) return false;
			// The bool's only setters are timelines, and it starts the other way.
			var setters = LogicEdges.Where( s => s.To == compare.Index ).ToList();
			if ( setters.Count == 0 || setters.Any( s => Logic[s.From].Kind != LevelLogicKind.Timeline ) ) return false;
			bool start = Logic[compare.Index].A != 0;
			return e.Event != (start ? OnTrueEvent : OnFalseEvent);
		}
		return into.Count == 0 || !into.All( Later );
	}

	const int OnTrueEvent = -1433512622, OnFalseEvent = -81881639;
	const string SwitchFeed = "switch:";

	string ResolveEnd( object end )
	{
		if ( end is string key ) return key;
		if ( end is not EbxImport x || !_partitionPlace.TryGetValue( x.FileGuid, out var place ) ) return null;
		var partition = Resolve( new EbxPointer { External = x } );
		var o = partition?.Objects.FirstOrDefault( p => p.InstanceGuid == x.ClassGuid );
		if ( o is null ) return null;
		var (blueprint, world) = (_blueprint, _logicWorld);
		_blueprint = partition.Root?["Name"] as string ?? blueprint;
		_logicWorld = place.Root;
		try { return KeyOf( o, Deref( place.Root["Interface"] ), place.Path, place.World ); }
		finally { (_blueprint, _logicWorld) = (blueprint, world); }
	}
}
