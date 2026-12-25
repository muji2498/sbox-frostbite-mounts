using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Levels;

namespace FrostbiteMounts;

/// <summary>
/// A prop whose look changes as it's damaged.
/// </summary>
public sealed class FrostbiteDestructible : Component, Component.IDamageable
{
	/// <summary>
	/// Names the prop the same on every player's machine.
	/// </summary>
	[Property] public string Key { get; set; }

	[Property] public string Mount { get; set; }
	[Property] public string Mesh { get; set; }

	/// <summary>
	/// The name hash of the object variation that gives it other shaders; 0 for none.
	/// </summary>
	[Property] public uint Variation { get; set; }

	/// <summary>
	/// Damage a sturdy piece takes per point of the health the game gives it.
	/// </summary>
	[Property] public float DamagePerHealth { get; set; } = 1;

	/// <summary>
	/// With a wreck standing in for the whole prop, a sturdy piece stops at its last state rather than leave a hole.
	/// </summary>
	[Property] public bool WreckHoldsPieces { get; set; }

	[Property] public bool Collides { get; set; } = true;

	/// <summary>
	/// Rides a part the level's sequences move, so its colliders aren't static.
	/// </summary>
	[Property] public bool Moves { get; set; }
	[Property] public string Level { get; set; }
	[Property] public int Index { get; set; } = -1;

	// A built level is saved and reloaded as a scene, keeping only properties, so the pieces and their states are looked up here.
	static readonly System.Collections.Concurrent.ConcurrentDictionary<string, LevelDestructible[]> Levels = new();

	internal static void Register( string level, IEnumerable<LevelDestructible> destructibles ) => Levels[level] = destructibles.ToArray();
	LevelDestructible Data => Level is not null && Levels.TryGetValue( Level, out var all ) && Index >= 0 && Index < all.Length ? all[Index] : null;

	// Its pieces' states and health are set when it's first damaged or built.
	bool Ready()
	{
		if ( _state is not null ) return true;
		if ( Data is not { } data ) return false;
		_state = new int[data.Pieces.Length];
		_health = data.Pieces.Select( p => p.States[0].Health ).ToArray();
		return true;
	}

	GameObject[] _pieces;
	int[] _state;
	float[] _health;
	readonly Dictionary<int, List<GameObject>> _lasting = new();

	// Its game, once read: nothing can be built from it before.
	FrostbiteGameMount MountOf => Sandbox.Mounting.Directory.Get( Mount ) is FrostbiteGameMount { Database: not null } mount ? mount : null;

	IEnumerable<int> Later
	{
		get
		{
			var first = Data.Pieces.Select( p => p.States[0].Part ).ToHashSet();
			return Data.Parts.Where( p => !first.Contains( p ) );
		}
	}

	internal bool Build()
	{
		if ( !Ready() || MountOf is not { } mount ) return false;
		if ( FrostbiteModelLoader.Parts( mount, Mesh, Later.ToList(), except: true, open: HasGlass, variation: Variation ) is not { } whole ) return false;
		AddPart( GameObject, whole );
		return true;
	}

	ModelRenderer AddPart( GameObject go, Model model )
	{
		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = model;
		if ( Collides ) go.AddComponent<ModelCollider>().Static = !Moves;
		return renderer;
	}

	void Split()
	{
		if ( _pieces is not null || !Ready() || MountOf is not { } mount ) return;
		_pieces = new GameObject[Data.Pieces.Length];
		// Parts no state shows stay as they are.
		if ( FrostbiteModelLoader.Parts( mount, Mesh, Data.Parts.ToList(), except: true, open: HasGlass, variation: Variation ) is { } rest )
			AddPart( new GameObject( GameObject, true, "Fixed" ), rest );
		for ( int i = 0; i < _pieces.Length; i++ )
		{
			_pieces[i] = new GameObject( GameObject, true, $"Piece {i}" );
			_pieces[i].AddComponent<FrostbitePiece>().Index = i;
			Show( i, _state[i] );
		}
		if ( Components.Get<ModelRenderer>() is { } whole ) whole.Enabled = false;
		if ( Components.Get<ModelCollider>() is { } collider ) collider.Enabled = false;
	}

	async Task SplitOnceRead()
	{
		if ( Sandbox.Mounting.Directory.Get( Mount ) is { } mount && await mount.PrepareAsync() && IsValid ) Split();
	}

	void Show( int piece, int state )
	{
		var go = _pieces[piece];
		int part = Data.Pieces[piece].States[state].Part;
		var model = part >= 0 && MountOf is { } mount ? FrostbiteModelLoader.Parts( mount, Mesh, new[] { part }, open: HasGlass && !IsGlass( part ), variation: Variation ) : null;
		var renderer = go.Components.Get<ModelRenderer>( true );
		if ( model is null )
		{
			if ( renderer is not null ) renderer.Enabled = false;
			if ( go.Components.Get<ModelCollider>( true ) is { } gone ) gone.Enabled = false;
			return;
		}
		if ( renderer is null ) renderer = AddPart( go, model );
		renderer.Model = model;
		renderer.Enabled = true;
		if ( go.Components.Get<ModelCollider>( true ) is { } collider ) { collider.Model = model; collider.Enabled = true; }
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		Components.GetInAncestors<FrostbiteMover>()?.Shot();
		if ( Key is not null && damage.Damage > 0 && _pieces is null ) RequestDamage( Key, -1, damage.Position, damage.Damage );
	}

	internal void Damage( int piece, float amount )
	{
		if ( Key is not null && amount > 0 ) RequestDamage( Key, piece, default, amount );
	}

	static FrostbiteDestructible Find( string key ) => Game.ActiveScene?.GetAllComponents<FrostbiteDestructible>().FirstOrDefault( d => d.Key == key );

	[Rpc.Host]
	static void RequestDamage( string key, int piece, Vector3 at, float amount )
	{
		if ( Find( key ) is not { } prop || !prop.Ready() || prop.MountOf is null ) return;
		prop.ReadingOnce( () =>
		{
			if ( piece < 0 )
			{
				prop.Split();
				piece = prop.Nearest( at );
			}
			prop.Hurt( piece, amount );
		} );
	}

	// All that a prop breaks into is made of the one mesh.
	void ReadingOnce( Action act )
	{
		FrostbiteModelLoader.Keep( Mount, Mesh );
		try { act(); }
		finally { FrostbiteModelLoader.Keep( Mount, null ); }
	}

	// Leaves what's left of it once all of it is destroyed.
	internal void Ruin()
	{
		if ( !Ready() ) return;
		for ( int i = 0; i < Data.Pieces.Length; i++ ) Enter( i, Data.Pieces[i].States.Length - 1, true );
	}

	int Wreck()
	{
		var pieces = Data.Pieces;
		for ( int i = 0; i < pieces.Length; i++ )
			if ( pieces[i].Supported && pieces[i].States[^1].Part >= 0 ) return i;
		return -1;
	}

	bool Held( int piece, int wreck ) =>
		WreckHoldsPieces && wreck >= 0 && piece != wreck && !Fragile( piece ) && Data.Pieces[piece].States is { Length: >= 2 } states && states[^1].Part < 0;

	// The level marks fragile pieces (a car's glass, say); a part drawn wholly in glass, such as a shop window's pane, goes at a shot too.
	bool Fragile( int piece ) => Data.Pieces[piece].Fragile || IsGlass( Data.Pieces[piece].States[_state[piece]].Part );

	readonly Dictionary<int, bool> _glass = new();
	bool? _hasGlass;

	// A piece of glass set in the others, which then have an opening to shoot through.
	bool HasGlass => _hasGlass ??= Data.Pieces.Length > 1 && Data.Pieces.Any( p => IsGlass( p.States[0].Part ) );

	bool IsGlass( int part )
	{
		if ( part < 0 || MountOf is not { } mount ) return false;
		if ( _glass.TryGetValue( part, out bool glass ) ) return glass;
		var materials = FrostbiteModelLoader.Parts( mount, Mesh, new[] { part }, variation: Variation )?.Materials.ToList();
		return _glass[part] = materials is { Count: > 0 } && materials.All( m => m.Shader?.ResourcePath == FrostbiteMaterials.GlassShaderPath );
	}

	void Hurt( int piece, float amount )
	{
		if ( piece < 0 || piece >= _state.Length ) return;
		var states = Data.Pieces[piece].States;
		if ( states.Length < 2 || _state[piece] == states.Length - 1 ) return;
		int wreck = Wreck();
		bool held = Held( piece, wreck );
		// Already as far as it goes by itself: the damage goes to the body.
		if ( held && _state[piece] >= states.Length - 2 )
		{
			Hurt( wreck, amount );
			return;
		}
		// Glass goes at a shot.
		_health[piece] = Fragile( piece ) ? states[^1].Health : _health[piece] - amount / MathF.Max( DamagePerHealth, 1 );
		int next = _state[piece];
		int last = held ? states.Length - 2 : states.Length - 1;
		while ( next < last && _health[piece] <= states[next + 1].Health ) next++;
		if ( next != _state[piece] ) BroadcastState( Key, piece, next );
	}

	// How much nearer, in inches, a piece has to be to count as the one hit.
	const float SamePlace = 0.5f;

	// The piece at a point; where one is set in another, a pane in its frame say, the smaller.
	int Nearest( Vector3 at )
	{
		int best = -1;
		float bestDistance = float.MaxValue, bestSize = 0;
		for ( int i = 0; i < _pieces.Length; i++ )
		{
			if ( _state[i] == Data.Pieces[i].States.Length - 1 || _pieces[i].Components.Get<ModelRenderer>() is not { Enabled: true, Model: { } model } ) continue;
			var bounds = model.Bounds.Transform( _pieces[i].WorldTransform );
			float distance = bounds.ClosestPoint( at ).Distance( at );
			float size = bounds.Size.Length;
			if ( distance < bestDistance - SamePlace || distance < bestDistance + SamePlace && size < bestSize ) (best, bestDistance, bestSize) = (i, distance, size);
		}
		return best;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void BroadcastState( string key, int piece, int state ) => Find( key )?.Break( piece, state );

	void Break( int piece, int state ) => ReadingOnce( () => Enter( piece, state, true ) );

	void Enter( int piece, int state, bool effects )
	{
		if ( !Ready() || piece < 0 || piece >= _state.Length || state <= _state[piece] ) return;
		Split();
		_state[piece] = state;
		// Shown once its game is read.
		if ( _pieces is null )
		{
			_ = SplitOnceRead();
			return;
		}
		var states = Data.Pieces[piece].States;
		Show( piece, state );

		// What the state it left kept going stops.
		if ( _lasting.Remove( piece, out var lasting ) )
			foreach ( var go in lasting ) go.Destroy();
		bool last = state == states.Length - 1;
		if ( effects )
			foreach ( var effect in states[state].Effects )
				Play( piece, effect, oneShot: last );

		// A wreck stands in for the whole prop: the rest go with it.
		if ( last && states[state].Part >= 0 )
		{
			for ( int i = 0; i < _pieces.Length; i++ )
				if ( i != piece ) Enter( i, Data.Pieces[i].States.Length - 1, false );
		}
		// The piece the rest sit in, buckled: its glass can't stay where the frame was.
		else if ( Data.Pieces[piece].Supported )
		{
			for ( int i = 0; i < _pieces.Length; i++ )
				if ( i != piece && Data.Pieces[i].Fragile ) Enter( i, Data.Pieces[i].States.Length - 1, effects );
		}
	}

	void Play( int piece, LevelPieceEffect effect, bool oneShot )
	{
		var go = oneShot ? new GameObject( true, "Effect" ) : new GameObject( _pieces[piece], true, "Effect" );
		go.Flags |= GameObjectFlags.NotSaved;
		go.WorldTransform = WorldTransform.ToWorld( FrostbiteLevelLoader.ToTransform( effect.Transform ) );
		var fx = go.AddComponent<FrostbiteEffect>( false );
		fx.Mount = Mount;
		fx.Effect = effect.Effect;
		fx.OneShot = oneShot;
		fx.Enabled = true;
		if ( !oneShot )
		{
			if ( !_lasting.TryGetValue( piece, out var list ) ) _lasting[piece] = list = new();
			list.Add( go );
		}
	}
}

public sealed class FrostbitePiece : Component, Component.IDamageable
{
	[Property] public int Index { get; set; }

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		Components.GetInAncestors<FrostbiteDestructible>()?.Damage( Index, damage.Damage );
		Components.GetInAncestors<FrostbiteMover>()?.Shot();
	}
}
