using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Levels;

namespace FrostbiteMounts;

/// <summary>
/// A level's meshes. Those around where players start are placed as its scene is built, the rest as it's played; see <see cref="FrostbiteStreaming"/>.
/// </summary>
sealed partial class FrostbiteLevelLoader
{
	/// <summary>
	/// What a level's scene was built from, which outlives the building: what comes in later is placed from it. Its extents
	/// are where the middle of each of its meshes stands, and how far it reaches from there.
	/// </summary>
	internal sealed record Source( FrostbiteLevelLoader Loader, LevelReader Level, (Vector3 Middle, float Radius)[] Extents )
	{
		IDisposable _reads;

		/// <summary>Leaves what's keeping the level's reads open for what goes on reading it as it's played.</summary>
		public void LeaveReads( IDisposable reads ) => _reads = reads;

		/// <summary>Takes over what's keeping the level's reads; null if it isn't open.</summary>
		public IDisposable TakeReads()
		{
			var reads = _reads;
			_reads = null;
			return reads;
		}
	}

	static readonly ConcurrentDictionary<string, Source> Sources = new();

	/// <summary>What a level's scene was built from; null if this mount hasn't built it.</summary>
	internal static Source SourceOf( FrostbiteGameMount mount, string key ) =>
		key is not null && Sources.TryGetValue( key, out var source ) && source.Loader.Host == mount ? source : null;

	/// <summary>Reads what the level's scene is built from. Any thread will do.</summary>
	internal Source ReadSource()
	{
		var db = Host.Database;
		var level = LevelReader.Read( db, levelName, gameMode );
		return Sources[LevelKey] = new Source( this, level, ExtentsOf( db, level ) );
	}

	/// <summary>Drops what a mount's levels were built from.</summary>
	internal static void Release( string mount )
	{
		foreach ( var key in Sources.Keys )
			if ( key.StartsWith( $"{mount}:", StringComparison.OrdinalIgnoreCase ) && Sources.TryRemove( key, out var source ) ) source.TakeReads()?.Dispose();
	}

	static (Vector3 Middle, float Radius)[] ExtentsOf( AssetDatabase db, LevelReader level )
	{
		db.Fetch( level.Meshes.Select( m => m.Mesh ) );
		var sizes = new Dictionary<string, BBox>();
		foreach ( var name in level.Meshes.Select( m => m.Mesh ).Distinct() )
		{
			BBox size = default;
			try
			{
				if ( db.Res.TryGetValue( name, out var res ) && db.ReadMeshSet( res ) is { } set )
					size = BBox.FromPoints( new[] { FrostbiteModelLoader.ConvertPosition( set.BoundsMin ), FrostbiteModelLoader.ConvertPosition( set.BoundsMax ) } );
			}
			catch { }
			sizes[name] = size;
		}
		return level.Meshes.Select( m =>
		{
			var bounds = sizes[m.Mesh].Transform( ToTransform( m.Transform ) );
			return (bounds.Center, bounds.Size.Length / 2);
		} ).ToArray();
	}

	// How near where players start, in inches, a mesh is placed as the scene is built, and how much of the view one further off
	// has to take up to be.
	const float StartReach = 50 * FrostbiteModelLoader.Scale, StartProminence = 0.1f;

	/// <summary>
	/// How much a mesh stands out from a place: what's near by how near it is, over 1, and anything else by how much of the
	/// view it takes up, under it.
	/// </summary>
	internal static float Prominence( (Vector3 Middle, float Radius) extent, Vector3 from )
	{
		float away = MathF.Max( extent.Middle.Distance( from ) - extent.Radius, 0 );
		return away <= StartReach ? 2 - away / StartReach : extent.Radius / (away + extent.Radius);
	}

	// The meshes placed as the scene is built, by name: what stands out from where players start, and what the level drives
	// or colours from its first moment, whose parts are looked for only then.
	HashSet<string> AtStart( LevelReader level, (Vector3 Middle, float Radius)[] extents, Vector3 start )
	{
		var first = new HashSet<string>();
		for ( int i = 0; i < level.Meshes.Count; i++ )
		{
			var mesh = level.Meshes[i];
			if ( mesh.Animation >= 0 || mesh.ShaderValues is { Length: > 0 } || mesh.Mover >= 0 && GameConventions.Mentions( mesh.Mesh, Conventions.CaptureFlagMeshWords )
				|| Prominence( extents[i], start ) >= StartProminence )
				first.Add( mesh.Mesh );
		}
		return first;
	}

	/// <summary>
	/// Where a level's meshes are placed, and what they join there.
	/// </summary>
	internal sealed class Placement
	{
		public GameObject Root { get; init; }
		public LevelReader Level { get; init; }
		// What stands well outside where it's played needs nothing to collide with.
		public PlayArea PlayArea { get; init; }
		public BBox BakeArea { get; init; }
		public GameObject[] Poses { get; init; }
		public FrostbiteDoor[] Doors { get; init; }
		public FrostbiteColliders Colliders { get; init; }
		public FrostbiteLightmaps.Level Lightmaps { get; init; }
		public int Placed { get; set; }
		public int Missing { get; set; }
		public int Unplayed { get; set; }
		public int Ladders { get; set; }
	}

	/// <summary>Takes up the placing of a level's meshes in a scene that was built before.</summary>
	internal Placement Rejoin( GameObject root, LevelReader level )
	{
		var movers = root.Components.GetAll<FrostbiteMover>( FindMode.EverythingInDescendants ).Where( m => m.Key is not null ).DistinctBy( m => m.Key ).ToDictionary( m => m.Key );
		var doors = root.Components.GetAll<FrostbiteDoor>( FindMode.EverythingInDescendants ).Where( d => d.Key is not null ).DistinctBy( d => d.Key ).ToDictionary( d => d.Key );
		return new Placement
		{
			Root = root,
			Level = level,
			PlayArea = new PlayArea( LevelCombatAreas.Read( Host.Database, levelName ) ),
			BakeArea = root.Components.Get<FrostbiteLightmap>( true )?.Area ?? default,
			Poses = Enumerable.Range( 0, level.Movers.Count ).Select( i => movers.GetValueOrDefault( MoverKey( i ) )?.Pose ).ToArray(),
			Doors = Enumerable.Range( 0, level.Doors.Count ).Select( i => doors.GetValueOrDefault( DoorKey( i ) ) ).ToArray(),
			Colliders = root.Components.Get<FrostbiteColliders>( true ),
			Lightmaps = FrostbiteLightmaps.Of( LevelKey ),
		};
	}

	string MoverKey( int mover ) => $"{LevelKey}#{mover}";
	string DoorKey( int door ) => $"{LevelKey}!{door}";
	string PathOf( string mesh ) => $"mount://{Host.Ident}/{mesh}.vmdl";

	/// <summary>Loads the model of one of the level's meshes; null if there's none to place.</summary>
	internal Model LoadMesh( Placement to, string name )
	{
		long t = System.Diagnostics.Stopwatch.GetTimestamp();
		// A piece played in place plays the animation set its level names.
		int played = to.Level.Animations.Count == 0 ? -1 : to.Level.Meshes.Where( m => m.Mesh == name ).Select( m => m.Animation )
			.FirstOrDefault( a => a >= 0 && a < to.Level.Animations.Count && to.Level.Animations[a].Set is not null, -1 );
		if ( played >= 0 ) FrostbiteModelLoader.PieceSets[(Host.Ident, name)] = to.Level.Animations[played].Set;
		// Placing it can take more models of it.
		FrostbiteModelLoader.Keep( Host.Ident, name );
		var model = Model.Load( PathOf( name ) );
		LoadProfile.Add( "Model.Load", t );
		if ( model is { IsError: false } ) return model;
		if ( !FrostbiteModelLoader.IsUndrawn( Host.Database, name ) ) to.Missing++;
		return null;
	}

	/// <summary>The object that holds all the level's meshes of one name.</summary>
	internal GameObject FolderFor( Placement to, string name ) => new( to.Root, true, FileName( name ) );

	/// <summary>Places one of the level's meshes; null for one that's a prop, which <see cref="FrostbiteProps"/> spawns.</summary>
	internal GameObject PlaceMesh( Placement to, int index, Model model, GameObject parent )
	{
		long t = System.Diagnostics.Stopwatch.GetTimestamp();
		var go = Place( to, index, model, parent );
		LoadProfile.Add( "game objects", t );
		to.Placed++;
		return go;
	}

	GameObject Place( Placement to, int index, Model model, GameObject parent )
	{
		var level = to.Level;
		var mesh = level.Meshes[index];
		var name = mesh.Mesh;
		var place = ToTransform( mesh.Transform );
		uint variation = VariationOf( name, mesh );
		// A small screen stays part of the level: players who join get props as their mesh is.
		bool screen = variation != 0 && Host.Database.Formats.Materials.ShowsMovie( Host.Database, name, variation );
		if ( !screen && IsProp( mesh, model, name ) && to.PlayArea.Reaches( model.Bounds.Transform( place ) ) )
		{
			to.Root.Components.GetOrCreate<FrostbiteProps>().Add( new() { Model = PathOf( name ), Transform = place, Loose = mesh.Loose, Glow = GlowOf( name, mesh.Variation ) } );
			return null;
		}
		// A part that moves goes under its pose, wherever that is by now, its collider moving with it.
		bool moves = mesh.Mover >= 0 && to.Poses[mesh.Mover].IsValid();
		var go = new GameObject( moves ? to.Poses[mesh.Mover] : parent, true, moves ? FileName( name ) : null );
		if ( moves ) go.LocalTransform = StartOf( level.Movers[mesh.Mover] ).ToLocal( place );
		else go.WorldTransform = place;
		NoteFixture( go, mesh, variation );
		if ( mesh.Animation >= 0 )
		{
			var skinned = go.AddComponent<SkinnedModelRenderer>();
			skinned.Model = FrostbiteModelLoader.Variation( Host, name, variation ) ?? model;
			skinned.UseAnimGraph = false;
			var animated = go.AddComponent<FrostbiteAnimated>();
			animated.Driver = level.Animations[mesh.Animation].Driver;
			animated.Animation = mesh.Animation;
			animated.Loops = level.Animations[mesh.Animation] is { AutoStart: true, Looping: true };
		}
		// Whole, without the parts it only shows once hit.
		else if ( mesh.Destructible >= 0
			&& AddDestructible( go, mesh.Destructible, name, variation, index, moves || to.PlayArea.Reaches( model.Bounds.Transform( go.WorldTransform ) ), moves ) )
		{
			if ( mesh.ShaderValues is { Length: > 0 } ) AddShaderValues( go, go.Components.Get<ModelRenderer>(), level, name, mesh.ShaderValues, mesh.Variation );
			else if ( variation == 0 && GlowOf( name, mesh.Variation ) is { } glow ) go.AddComponent<FrostbiteGlow>().Color = glow;
		}
		else
		{
			var renderer = go.AddComponent<ModelRenderer>();
			renderer.Model = FrostbiteModelLoader.Variation( Host, name, variation ) ?? model;
			var glass = FrostbiteModelLoader.VariationName( name, variation );
			if ( FrostbiteGlass.Panes.ContainsKey( (Host.Ident, glass) ) )
			{
				var windows = go.Components.Create<FrostbiteWindows>( false );
				windows.Mount = Host.Ident;
				windows.Mesh = glass;
				windows.Key = $"{LevelKey}#{index}";
				windows.Moves = moves;
				windows.Enabled = true;
				windows.Build();
			}
			if ( mesh.Structure >= 0 && !moves ) AddStructure( go, mesh.Structure, name, variation, index );
			if ( mesh.ShaderValues is { Length: > 0 } && AddShaderValues( go, renderer, level, name, mesh.ShaderValues, mesh.Variation ) )
			{
				if ( mesh.Ladder ) { AddLadder( go, model, !moves ); to.Ladders++; }
				to.Lightmaps?.Light( go, mesh );
				return go;
			}
			if ( variation == 0 && mesh.ShaderValues is not { Length: > 0 } && GlowOf( name, mesh.Variation ) is { } glow ) go.AddComponent<FrostbiteGlow>().Color = glow;
			bool boat = !moves && IsBoat( name );
			// A collider nothing switches comes in once the level plays; see FrostbiteColliders.
			bool later = !moves && !boat && mesh.Explosive < 0 && mesh.Enabled < 0 && mesh.Visible < 0 && mesh.Breakable < 0;
			if ( moves || boat || to.PlayArea.Reaches( model.Bounds.Transform( go.WorldTransform ) ) )
				AddCollider( go, model, name, !moves && !boat, later ? to.Colliders : null );
			else to.Unplayed++;
			if ( boat ) go.AddComponent<FrostbiteFloating>();
		}
		to.Lightmaps?.Light( go, mesh );
		if ( mesh.Ladder ) { AddLadder( go, model, !moves ); to.Ladders++; }
		if ( mesh.Explosive >= 0 ) AddExplosive( go, level.Explosives[mesh.Explosive], index );
		if ( moves && level.Movers[mesh.Mover].Door is >= 0 and var door ) go.AddComponent<FrostbiteDoorHandle>().Door = to.Doors[door];
		if ( mesh.Enabled >= 0 || mesh.Visible >= 0 )
		{
			var switched = go.AddComponent<FrostbiteSwitched>();
			switched.Enabled = mesh.Enabled;
			switched.Visible = mesh.Visible;
		}
		// A big mesh in the play area that never moves, changes or goes is lightmapped.
		if ( !moves && mesh.Animation < 0 && mesh.Enabled < 0 && mesh.Visible < 0 && mesh.Breakable < 0 && mesh.Explosive < 0 && !IsBoat( name )
			&& model.Bounds.Size.Length * go.WorldScale.x >= FrostbiteLightmap.SmallestBaked && to.BakeArea.Overlaps( model.Bounds.Transform( go.WorldTransform ) ) )
		{
			go.Flags |= GameObjectFlags.Static;
			go.AddComponent<FrostbiteBaked>().Mesh = index;
		}
		if ( mesh.Breakable >= 0 )
		{
			var data = level.Breakables[mesh.Breakable];
			var breakable = go.AddComponent<FrostbiteBreakable>();
			breakable.Key = $"{LevelKey}%{mesh.Breakable}";
			breakable.Index = mesh.Breakable;
			breakable.Health = MathF.Max( data.Health, 1 );
			breakable.Node = data.Node;
			breakable.Event = data.Event;
		}
		return go;
	}

	// Where a mover's pose stands before anything moves it.
	static Transform StartOf( LevelMover mover ) => ToTransform( mover.Parent ).ToWorld( ToTransform( mover.Start ) );
}
