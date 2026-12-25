using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Frostbite.Levels;

namespace FrostbiteMounts;

/// <summary>
/// Draws what's scattered over a level's ground round the camera: grass, plants, stones, and pictures of trees far off. The ground is
/// halved into ever smaller squares, the small ones filled only close by, each on a worker thread as the camera nears it.
/// </summary>
public sealed class FrostbiteGroundCover : Component
{
	/// <summary>The mount the level is of.</summary>
	[Property] public string Mount { get; set; }

	/// <summary>The level.</summary>
	[Property] public string Level { get; set; }

	/// <summary>
	/// How much of it is drawn: the game's own setting of the same name as the player's graphics quality. Only the engine can read that,
	/// but it sets the quality of the shadows too, each of which allows the sun one cascade more than the last.
	/// </summary>
	internal static ScatterQuality Quality => (ScatterQuality)(Math.Clamp( ConsoleSystem.GetValue( "r.shadows.csm.maxcascades" ).ToInt( MostCascades ), 1, MostCascades ) - 1);

	const int MostCascades = 4;

	// A level's scatter, and the linear colour of the ground under each layer it's on.
	internal sealed record Cover( TerrainScatterer Scatterer, Dictionary<int, Vector3> Ground );

	// Each level's at the quality it was last asked for.
	static readonly ConcurrentDictionary<(string Mount, string Level), (ScatterQuality Quality, Task<Cover> Cover)> Reading = new();

	/// <summary>Has a level's scatter read by whoever gives its task a result.</summary>
	internal static void Register( string mount, string level, ScatterQuality quality, Task<Cover> reading ) => Reading[(mount, level)] = (quality, reading);

	/// <summary>Drops what's kept of a mount's levels; a scene that still draws one reads it again.</summary>
	internal static void Release( string mount )
	{
		foreach ( var key in Reading.Keys ) if ( key.Mount == mount ) Reading.TryRemove( key, out _ );
	}

	/// <summary>
	/// Reads what's scattered over a level's terrain; null where nothing is. Touches nothing of the engine's, so it can run on any thread.
	/// </summary>
	internal static Cover Read( FrostbiteGameMount host, Frostbite.AssetDatabase db, string level, string terrain, ScatterQuality quality, IReadOnlyList<TerrainPatch> patches = null )
	{
		if ( db.Formats.TerrainScatter is null || TerrainScatterer.Read( db, terrain, level, quality, patches ) is not { } scatterer ) return null;
		foreach ( var mesh in scatterer.Meshes ) db.Formats.Materials.LoadShadersOf( db, mesh.Mesh );
		return new Cover( scatterer, TerrainGround.Under( db, terrain, level, scatterer.Meshes.Select( m => m.Layer ), t => FrostbiteMaterials.TextureInfo( host, t )?.Mean ) );
	}

	/// <summary>
	/// Builds what's scattered over a level with its other models, so that its shaders are compiled with theirs. False where nothing is.
	/// </summary>
	internal static bool Prepare( FrostbiteGameMount host, string level )
	{
		if ( !Reading.TryGetValue( (host.Ident, level), out var reading ) ) return false;
		try { return reading.Cover.Result is { } cover && Models( host, cover ).Count > 0; }
		catch ( Exception e )
		{
			Log.Warning( $"{host.Title} {level}: what's scattered over its ground can't be read: {e.InnerException?.Message ?? e.Message}" );
			return false;
		}
	}

	static Dictionary<(ScatteredMesh Mesh, int Tile), (Model Model, float Foot)> Models( FrostbiteGameMount host, Cover cover )
	{
		var models = new Dictionary<(ScatteredMesh, int), (Model, float)>();
		foreach ( var mesh in cover.Scatterer.Meshes )
			for ( int tile = 0; tile < Math.Max( 1, mesh.TileWeights.Count ); tile++ )
			{
				// Its weights are running totals: one no higher than the last is a picture that's never drawn.
				if ( tile > 0 && mesh.TileWeights[tile] <= mesh.TileWeights[tile - 1] ) continue;
				Vector3? ground = cover.Ground.TryGetValue( mesh.Layer, out var color ) ? color : null;
				if ( FrostbiteModelLoader.Scattered( host, mesh, tile, cover.Scatterer.ReachOf( mesh.FirstLevel ), ground ) is { } model ) models[(mesh, tile)] = (model, model.Bounds.Mins.z);
			}
		return models;
	}

	// A square is filled a little before the camera comes in reach of it, and emptied further out than that, so that turning back
	// and forth over an edge does neither.
	const float FilledWithin = 1.1f, KeptWithin = 1.25f;
	// Squares being filled at once, and the milliseconds a frame spends drawing the filled ones.
	const int AtOnce = 2;
	const double DrawBudget = 1;

	sealed class Patch
	{
		public ScatteredMesh Mesh;
		public Model Model;
		public Transform[] Placed;
		public SceneModelInstances Drawn;
	}

	sealed class Square
	{
		public int Level, X, Z;
		// How far the camera is from it, in metres.
		public float Distance;
		public List<Patch> Patches;
	}

	// What's being read, null once it's drawn, and the quality last asked for.
	Task<Cover> _reading;
	ScatterQuality? _asked;
	Cover _cover;
	Dictionary<(ScatteredMesh Mesh, int Tile), (Model Model, float Foot)> _models;
	readonly Dictionary<(int Level, int X, int Z), Square> _squares = new();
	readonly List<Square> _empty = new();
	ConcurrentQueue<Square> _filled = new();
	int _filling;
	Vector3 _surveyed;
	bool _surveyedOnce;

	protected override void OnUpdate()
	{
		Open();
		if ( _models is null || Scene.Camera is not { } camera ) return;

		var eye = FrostbiteModelLoader.ToGamePosition( camera.WorldPosition );
		float step = _cover.Scatterer.SizeOf( _cover.Scatterer.Levels.Last() ) * 0.1f;
		if ( !_surveyedOnce || (eye - _surveyed).Length > step ) Survey( eye );
		Fill();
		Draw();
	}

	protected override void OnDisabled()
	{
		Clear();
		_reading = null;
		_asked = null;
	}

	// Has it read at the quality it's to be drawn at. What's drawn already stays until that's done.
	void Open()
	{
		var quality = Quality;
		if ( _asked == quality && _reading is null ) return;
		if ( Sandbox.Mounting.Directory.Get( Mount ) is not FrostbiteGameMount { Database: { } db } host ) return;
		if ( _asked != quality )
		{
			if ( !Reading.TryGetValue( (Mount, Level), out var known ) || known.Quality != quality )
			{
				var level = Level;
				known = (quality, GameTask.RunInThreadAsync( () => FrostbiteTerrainLoader.TerrainOf( host, level ) is { } terrain ? Read( host, db, level, terrain, quality ) : null ));
				Register( Mount, Level, known.Quality, known.Cover );
			}
			(_asked, _reading) = (quality, known.Cover);
		}
		if ( !_reading.IsCompleted ) return;

		Clear();
		if ( _reading.IsCompletedSuccessfully && _reading.Result is { } cover )
		{
			_cover = cover;
			_models = Models( host, cover );
		}
		else if ( _reading.IsFaulted ) Log.Warning( $"{Mount} {Level}: what's scattered over its ground can't be read: {_reading.Exception.InnerException?.Message}" );
		_reading = null;
	}

	void Clear()
	{
		foreach ( var square in _squares.Values ) Empty( square );
		_squares.Clear();
		_empty.Clear();
		// Those still being filled come to a queue nothing reads.
		_filled = new();
		_filling = 0;
		_cover = null;
		_models = null;
		_surveyedOnce = false;
	}

	static void Empty( Square square )
	{
		if ( square.Patches is null ) return;
		foreach ( var patch in square.Patches ) patch.Drawn?.Delete();
		square.Patches = null;
	}

	// Finds the squares in reach of the camera, and empties those that aren't any longer.
	void Survey( Vector3 eye )
	{
		(_surveyed, _surveyedOnce) = (eye, true);
		var scatterer = _cover.Scatterer;
		var area = scatterer.Area;
		foreach ( int level in scatterer.Levels )
		{
			float size = scatterer.SizeOf( level ), within = scatterer.ReachOf( level ) * FilledWithin;
			int First( float at ) => Math.Max( 0, (int)MathF.Floor( (at - within) / size ) );
			int Last( float at ) => Math.Min( (1 << level) - 1, (int)MathF.Floor( (at + within) / size ) );
			for ( int z = First( eye.z - area.Z ); z <= Last( eye.z - area.Z ); z++ )
				for ( int x = First( eye.x - area.X ); x <= Last( eye.x - area.X ); x++ )
				{
					if ( _squares.ContainsKey( (level, x, z) ) || Distance( level, x, z ) > within ) continue;
					var square = new Square { Level = level, X = x, Z = z };
					_squares[(level, x, z)] = square;
					_empty.Add( square );
				}
		}

		foreach ( var (key, square) in _squares.ToList() )
		{
			square.Distance = Distance( key.Level, key.X, key.Z );
			if ( square.Distance <= scatterer.ReachOf( key.Level ) * KeptWithin )
			{
				foreach ( var patch in square.Patches ?? new() ) CastShadows( square, patch );
				continue;
			}
			Empty( square );
			_squares.Remove( key );
			_empty.Remove( square );
		}
		// The nearest last, to be taken first; one that covers more counts as nearer.
		_empty.Sort( ( a, b ) => (b.Distance / scatterer.ReachOf( b.Level )).CompareTo( a.Distance / scatterer.ReachOf( a.Level ) ) );

		float Distance( int level, int x, int z )
		{
			float size = scatterer.SizeOf( level ), left = area.X + x * size, near = area.Z + z * size;
			float dx = eye.x - Math.Clamp( eye.x, left, left + size ), dz = eye.z - Math.Clamp( eye.z, near, near + size );
			return MathF.Sqrt( dx * dx + dz * dz );
		}
	}

	void Fill()
	{
		while ( _filling < AtOnce && _empty.Count > 0 )
		{
			var square = _empty[^1];
			_empty.RemoveAt( _empty.Count - 1 );
			_filling++;
			var (scatterer, models, filled) = (_cover.Scatterer, _models, _filled);
			_ = GameTask.RunInThreadAsync( () =>
			{
				var patches = new List<Patch>();
				try
				{
					foreach ( var growth in scatterer.Grow( square.Level, square.X, square.Z ) )
						if ( models.TryGetValue( (growth.Mesh, growth.Tile), out var model ) )
							patches.Add( new Patch { Mesh = growth.Mesh, Model = model.Model, Placed = growth.Places.Select( p => Stand( growth.Mesh, p, model.Foot ) ).ToArray() } );
				}
				catch ( Exception e ) { Log.Warning( $"Frostbite: what grows in square {square.Level}/{square.X}/{square.Z} can't be placed: {e.Message}" ); }
				square.Patches = patches;
				filled.Enqueue( square );
			} );
		}
	}

	static Transform Stand( ScatteredMesh mesh, TerrainScatterer.Place place, float foot )
	{
		var up = FrostbiteModelLoader.ConvertDirection( place.Up );
		var position = FrostbiteModelLoader.ConvertPosition( place.Position );
		if ( mesh.RestsOnGround ) position -= up * foot * place.Height;
		// What faces the camera is turned to it by its shader.
		var rotation = mesh.FacesCamera ? Rotation.Identity : Rotation.LookAt( FrostbiteModelLoader.ConvertDirection( place.Forward ), up );
		return new Transform( position, rotation, new Vector3( place.Width, place.Width, place.Height ) );
	}

	void Draw()
	{
		var spent = System.Diagnostics.Stopwatch.StartNew();
		while ( spent.Elapsed.TotalMilliseconds < DrawBudget && _filled.TryDequeue( out var square ) )
		{
			_filling--;
			// The camera may have left it meanwhile.
			if ( !_squares.TryGetValue( (square.Level, square.X, square.Z), out var wanted ) || wanted != square ) continue;
			foreach ( var patch in square.Patches ) Draw( square, patch );
		}
	}

	void Draw( Square square, Patch patch )
	{
		patch.Drawn?.Delete();
		patch.Drawn = new SceneModelInstances( Scene.SceneWorld, patch.Model );
		patch.Drawn.Tags.SetFrom( GameObject.Tags );
		// Its shader reads how far off it's drawn from the tint: how many levels come before this one, a bit to a channel.
		int before = square.Level - patch.Mesh.FirstLevel;
		var tints = new Color[patch.Placed.Length];
		Array.Fill( tints, new Color( before & 1, before >> 1 & 1, before >> 2 & 1 ) );
		patch.Drawn.SetInstances( patch.Placed, tints );
		CastShadows( square, patch );
	}

	static void CastShadows( Square square, Patch patch )
	{
		bool casts = patch.Mesh.CastsShadows && square.Distance < patch.Mesh.ShadowReach;
		if ( patch.Drawn is { } drawn && drawn.Flags.CastShadows != casts ) drawn.Flags.CastShadows = casts;
	}

	/// <summary>Draws again what's drawn with materials given other shaders: like a renderer, it keeps those they had when it was made.</summary>
	internal void Redraw( HashSet<Material> moved )
	{
		if ( _models is null ) return;
		var redrawn = _models.Values.Select( m => m.Model ).Where( m => m.Materials.Any( moved.Contains ) ).ToHashSet();
		foreach ( var square in _squares.Values )
			foreach ( var patch in square.Patches ?? new() )
				if ( patch.Drawn is not null && redrawn.Contains( patch.Model ) ) Draw( square, patch );
	}
}
