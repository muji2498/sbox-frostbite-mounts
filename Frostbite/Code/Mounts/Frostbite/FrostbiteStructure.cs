using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Frostbite.Levels;

namespace FrostbiteMounts;

/// <summary>
/// A building or a wall that comes apart: a piece that's hit hard enough breaks, and what only it held up comes down with it.
/// </summary>
public sealed class FrostbiteStructure : Component, Component.IDamageable
{
	/// <summary>
	/// Names it the same on every player's machine.
	/// </summary>
	[Property] public string Key { get; set; }

	[Property] public string Mount { get; set; }
	[Property] public string Mesh { get; set; }

	/// <summary>
	/// The name hash of the object variation that gives it other shaders; 0 for none.
	/// </summary>
	[Property] public uint Variation { get; set; }

	/// <summary>
	/// The level it's placed in, whose material grid says what a hit by one material does to another.
	/// </summary>
	[Property] public string Level { get; set; }

	/// <summary>
	/// The level's scene it's from, and which of its structures it is.
	/// </summary>
	[Property] public string Scenery { get; set; }
	[Property] public int Index { get; set; } = -1;

	// A built level is saved and reloaded as a scene, keeping only properties, so the pieces are looked up here.
	static readonly System.Collections.Concurrent.ConcurrentDictionary<string, LevelStructure[]> Levels = new();

	internal static void Register( string scenery, IEnumerable<LevelStructure> structures ) => Levels[scenery] = structures.ToArray();
	LevelStructure Data => Scenery is not null && Levels.TryGetValue( Scenery, out var all ) && Index >= 0 && Index < all.Length ? all[Index] : null;

	FrostbiteGameMount MountOf => Sandbox.Mounting.Directory.Get( Mount ) is FrostbiteGameMount { Database: not null } mount ? mount : null;

	MaterialGrid _grid;
	MaterialGrid Grid => _grid ??= Level is not null && MountOf is { Database: { } db } ? MaterialGrid.Of( db, Level ) : null;

	// Which pieces are gone, and the health of the rest, once it's first hit.
	bool[] _gone;
	float[] _health;
	GameObject[] _pieces;

	bool Ready()
	{
		if ( _gone is not null ) return true;
		if ( Data is not { } data ) return false;
		_gone = new bool[data.Pieces.Length];
		_health = data.Pieces.Select( p => MathF.Max( p.Health, 1 ) ).ToArray();
		return true;
	}

	static FrostbiteStructure Find( string key ) => Game.ActiveScene?.GetAllComponents<FrostbiteStructure>().FirstOrDefault( s => s.Key == key );

	// The blast it last took: every piece within reach passes the same one on.
	Component _blast;

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( Key is null || !Ready() ) return;
		int material = FrostbiteCombatWeapon.MaterialOf( damage );
		if ( damage.Weapon?.Components.Get<RadiusDamage>( true ) is { } blast )
		{
			if ( blast == _blast ) return;
			_blast = blast;
			// The damage is told by how far the building's own middle is, which says nothing about its walls.
			if ( Counts( blast.DamageAmount, material, true ) ) RequestBlast( Key, damage.Origin, blast.Radius, blast.DamageAmount, material );
		}
		else if ( Counts( damage.Damage, material, false ) ) RequestHit( Key, damage.Position, damage.Damage, material );
	}

	bool Counts( float amount, int material, bool blast ) => amount > 0 && Enumerable.Range( 0, _gone.Length ).Any( i => !_gone[i] && Taken( i, amount, material, blast ) > 0 );

	// The damage a piece takes from a hit. Of what isn't the game's own, a blast counts as a rocket's, and anything else only against glass.
	float Taken( int piece, float amount, int material, bool blast )
	{
		var data = Data.Pieces[piece];
		if ( data.Fixed ) return 0;
		if ( material < 0 && blast ) material = MountOf?.Database.Conventions.BlastMaterial ?? -1;
		if ( material >= 0 && Grid is { } grid ) return grid.Damage( material, data.Material ).Apply( amount );
		return blast || data.Fragile ? amount : 0;
	}

	[Rpc.Host]
	static void RequestHit( string key, Vector3 at, float amount, int material ) => _ = Find( key )?.TakeHit( at, amount, material );

	[Rpc.Host]
	static void RequestBlast( string key, Vector3 at, float radius, float amount, int material ) => _ = Find( key )?.TakeBlast( at, radius, amount, material );

	async Task TakeHit( Vector3 at, float amount, int material )
	{
		if ( !await SplitOnceRead() ) return;
		int piece = Standing.OrderBy( i => Distance( i, at ) ).FirstOrDefault( -1 );
		if ( piece >= 0 && Hurt( piece, amount, material, false ) ) Break( new() { piece }, at );
	}

	async Task TakeBlast( Vector3 at, float radius, float amount, int material )
	{
		if ( !await SplitOnceRead() ) return;
		var broken = new List<int>();
		foreach ( int piece in Standing )
		{
			float distance = Distance( piece, at );
			if ( distance < radius && Hurt( piece, amount * (1 - distance / radius), material, true ) ) broken.Add( piece );
		}
		if ( broken.Count > 0 ) Break( broken, at );
	}

	// Whether it's broken by it.
	bool Hurt( int piece, float amount, int material, bool blast )
	{
		float taken = Taken( piece, amount, material, blast );
		if ( taken <= 0 ) return false;
		_health[piece] -= taken;
		return _health[piece] <= 0 || Data.Pieces[piece].Fragile;
	}

	IEnumerable<int> Standing => Enumerable.Range( 0, _gone.Length ).Where( i => !_gone[i] );

	float Distance( int piece, Vector3 at ) => _pieces[piece].Components.Get<Collider>( true ) is { } collider ? collider.FindClosestPoint( at ).Distance( at ) : float.MaxValue;

	void Break( List<int> broken, Vector3 at )
	{
		var data = Data;
		var gone = _gone.ToArray();
		var held = Held( data, gone );
		for ( int next = 0; next < broken.Count; )
		{
			for ( ; next < broken.Count; next++ )
			{
				int piece = broken[next];
				gone[piece] = true;
				// Its glass can't stay where it was.
				foreach ( var (a, b) in data.Links )
					if ( (a == piece ? b : b == piece ? a : -1) is >= 0 and var other && !gone[other] && data.Pieces[other].Fragile && !broken.Contains( other ) ) broken.Add( other );
			}
			var still = Held( data, gone );
			broken.AddRange( Enumerable.Range( 0, gone.Length ).Where( i => !gone[i] && held[i] && !still[i] && !broken.Contains( i ) ) );
		}
		BroadcastBreak( Key, broken.ToArray(), at );
	}

	// Which pieces are held up: the fixed ones, and those that hold on to one that is.
	static bool[] Held( LevelStructure data, bool[] gone )
	{
		var held = data.Pieces.Select( ( p, i ) => p.Fixed && !gone[i] ).ToArray();
		for ( bool more = true; more; )
		{
			more = false;
			foreach ( var (a, b) in data.Links )
				if ( held[a] != held[b] && !gone[a] && !gone[b] ) held[a] = held[b] = more = true;
		}
		return held;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void BroadcastBreak( string key, int[] pieces, Vector3 at ) => FrostbiteStreaming.Tell( () => Find( key ), building => _ = building.Lose( pieces, at ) );

	async Task Lose( int[] pieces, Vector3 at )
	{
		if ( !await SplitOnceRead() ) return;
		foreach ( int piece in pieces ) Remove( piece, at );
	}

	// Its pieces can't be built before its game is read.
	async Task<bool> SplitOnceRead() =>
		Split() || Sandbox.Mounting.Directory.Get( Mount ) is { } mount && await mount.PrepareAsync() && IsValid && Split();

	// Takes the whole apart into its pieces; false while its game isn't read.
	bool Split()
	{
		if ( _pieces is not null ) return true;
		if ( !Ready() || MountOf is not { } mount ) return false;
		var whole = Components.Get<ModelRenderer>();
		var collider = Components.Get<ModelCollider>( true );
		_pieces = new GameObject[_gone.Length];
		for ( int i = 0; i < _pieces.Length; i++ )
		{
			var go = _pieces[i] = new GameObject( GameObject, true, $"Piece {i}" );
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			if ( PieceOf( mount, i ) is not { } model ) continue;
			var renderer = go.AddComponent<ModelRenderer>();
			renderer.Model = model;
			// The lightmaps go by it.
			if ( whole is not null ) renderer.Tint = whole.Tint;
			if ( collider is not null ) go.AddComponent<ModelCollider>().Static = true;
		}
		if ( whole is not null ) whole.Enabled = false;
		collider?.Destroy();
		return true;
	}

	// The meshes it breaks into, its own first, each with what reads the models made of it, one at a time. They're read
	// before it can break: it takes far too long at the first hit.
	internal static IEnumerable<(string Mesh, Func<IEnumerable<Model>> Read)> MeshesOf( FrostbiteGameMount mount, LevelStructure data, string mesh, uint variation )
	{
		yield return (mesh, () => FrostbiteModelLoader.PlacedParts( mount, mesh, Enumerable.Range( 0, data.Pieces.Length ), variation ));
		foreach ( var debris in data.Debris.Concat( data.Pieces.SelectMany( p => p.Leaves ).Select( l => l.Falling ) ).Where( d => d is not null ).DistinctBy( d => d.Mesh ) )
			yield return (debris.Mesh, () => FrostbiteModelLoader.PartsOf( mount, debris.Mesh, debris.Parts ));
		foreach ( var left in data.Pieces.SelectMany( p => p.Leaves ).Where( l => l.Falling is null ).Select( l => l.Mesh ).Distinct() )
			yield return (left, () => new[] { Model.Load( PathOf( mount.Ident, left ) ) });
	}

	// Reads what's heard and seen as it breaks, one at a time, giving each one's name.
	internal static IEnumerable<string> EffectsOf( FrostbiteGameMount mount, LevelStructure data )
	{
		foreach ( var sound in data.Pieces.Select( p => p.Sound ).Where( s => s is not null ).Distinct() )
		{
			SoundFile.Load( SoundPathOf( mount.Ident, sound ) );
			yield return sound;
		}
		foreach ( var effect in data.Pieces.SelectMany( p => p.Effects ).Select( e => e.Effect ).Distinct() )
		{
			FrostbiteEffect.ReadAhead( mount, effect );
			yield return effect;
		}
	}

	static string PathOf( string mount, string mesh ) => $"mount://{mount}/{mesh}.vmdl";
	static string SoundPathOf( string mount, string sound ) => $"mount://{mount}/{FrostbiteAmbienceLoader.OncePath( sound )}";

	Model PieceOf( FrostbiteGameMount mount, int piece ) => FrostbiteModelLoader.PlacedPart( mount, Mesh, piece, Variation );

	void Remove( int piece, Vector3 from )
	{
		if ( _gone[piece] ) return;
		_gone[piece] = true;
		var data = Data;
		var info = data.Pieces[piece];
		var go = _pieces[piece];
		var bounds = go.Components.Get<ModelRenderer>()?.Model?.Bounds ?? default;
		TakeAlong( go, bounds, info.TakesAlong, from );
		foreach ( var r in go.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelf ) ) r.Enabled = false;
		foreach ( var c in go.Components.GetAll<Collider>( FindMode.EverythingInSelf ) ) c.Enabled = false;

		foreach ( var effect in info.Effects ) Play( effect );
		if ( info.Sound is { } sound && SoundFile.Load( SoundPathOf( Mount, sound ) ) is { } file )
		{
			var handle = Sandbox.Sound.PlayFile( file, 1, 1, 0, 0 );
			if ( handle.IsValid() ) { handle.Position = WorldTransform.PointToWorld( bounds.Center ); handle.Distance = 15000; }
		}
		foreach ( var left in info.Leaves )
		{
			var place = WorldTransform.ToWorld( FrostbiteLevelLoader.ToTransform( left.Transform ) );
			if ( left.Falling is { } falling )
			{
				for ( int part = 0; part < falling.Parts; part++ ) FrostbiteDebris.Drop( Mount, falling, part, place, null, from );
				continue;
			}
			if ( Model.Load( PathOf( Mount, left.Mesh ) ) is not { IsError: false } model ) continue;
			var stays = new GameObject( GameObject, true, "Edge" );
			stays.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			stays.WorldTransform = place;
			stays.AddComponent<ModelRenderer>().Model = model;
		}
		if ( info.Debris >= 0 && info.Debris < data.Debris.Length && data.Debris[info.Debris] is { Parts: > 0 } debris )
			for ( int i = 0; i < Math.Min( info.MostDebris, debris.Parts ); i++ ) FrostbiteDebris.Drop( Mount, debris, i, WorldTransform, bounds, from );
	}

	// The panes of a piece have as many shards between them as one that's shot has, but each at least this many.
	const int FewestShards = 6;

	// Its glass goes with a piece, and with some whatever else is on them.
	void TakeAlong( GameObject piece, BBox bounds, bool others, Vector3 from )
	{
		var solid = piece.Components.Get<Collider>();
		bool On( Transform place, BBox thing )
		{
			var there = thing.Transform( WorldTransform.ToLocal( place ) );
			if ( !FrostbiteFixture.Within( bounds, there ) ) return false;
			// It has to touch the piece too: one that turns a corner has room beside it.
			var middle = WorldTransform.PointToWorld( there.Center );
			return solid is null || solid.FindClosestPoint( middle ).Distance( middle ) <= there.Size.Length / 2;
		}
		var panes = others ? Scene.GetAllComponents<FrostbiteGlass>() : Components.GetAll<FrostbiteGlass>( FindMode.EnabledInSelfAndDescendants );
		var broken = panes.Where( p => !p.Broken && p.Components.Get<ModelRenderer>()?.Model is { } pane && On( p.WorldTransform, pane.Bounds ) ).ToList();
		foreach ( var glass in broken )
		{
			var middle = glass.WorldTransform.PointToWorld( glass.Components.Get<ModelRenderer>().Model.Bounds.Center );
			glass.Break( middle, (middle - from).Normal, Math.Max( FrostbiteGlass.MostShards / broken.Count, FewestShards ) );
		}
		if ( !others ) return;
		foreach ( var fixture in Scene.GetAllComponents<FrostbiteFixture>().ToList() ) fixture.Lose( On );
	}

	void Play( LevelPieceEffect effect )
	{
		var go = new GameObject( true, "Effect" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.WorldTransform = WorldTransform.ToWorld( FrostbiteLevelLoader.ToTransform( effect.Transform ) );
		var fx = go.AddComponent<FrostbiteEffect>( false );
		fx.Mount = Mount;
		fx.Effect = effect.Effect;
		fx.OneShot = true;
		fx.Enabled = true;
	}
}
