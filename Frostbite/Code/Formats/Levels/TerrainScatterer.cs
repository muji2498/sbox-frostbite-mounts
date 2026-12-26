using System;
using System.Collections.Generic;
using System.Linq;

namespace Frostbite.Levels;

/// <summary>
/// Places what's scattered over a terrain's ground, a square at a time: the terrain is halved into four squares once for each level, and
/// a mesh stands in the squares of its own levels while the camera is near enough to them. A square always comes out the same.
/// </summary>
public sealed class TerrainScatterer
{
	/// <summary>One of a square's meshes, in the world's metres: the ways up and forward it stands, and how wide and high it is.</summary>
	public readonly record struct Place( Vector3 Position, Vector3 Up, Vector3 Forward, float Width, float Height );

	/// <summary>A square's meshes of a kind that are drawn with one of the pictures in its textures.</summary>
	public sealed record Growth( ScatteredMesh Mesh, int Tile, List<Place> Places );

	readonly TerrainScatter _scatter;
	readonly TerrainGrowth _growth;
	readonly TerrainDrape _ground;
	readonly (float X, float Z, float Size) _area;

	TerrainScatterer( TerrainScatter scatter, TerrainGrowth growth, TerrainDrape ground, (float, float, float) area ) => (_scatter, _growth, _ground, _area) = (scatter, growth, ground, area);

	public IReadOnlyList<ScatteredMesh> Meshes => _scatter.Meshes;

	/// <summary>The levels with anything in their squares.</summary>
	public IEnumerable<int> Levels => _scatter.Meshes.SelectMany( m => Enumerable.Range( m.FirstLevel, m.Levels ) ).Distinct().OrderBy( l => l );

	public (float X, float Z, float Size) Area => _area;

	/// <summary>How many of the game's shaders for where things grow can't be read, for a check of them.</summary>
	public int Unread => _growth.Unread;

	/// <summary>The side of a level's squares, in metres.</summary>
	public float SizeOf( int level ) => _area.Size / (1 << level);

	/// <summary>How far from the camera a level's squares have anything in them, in metres.</summary>
	public float ReachOf( int level ) => SizeOf( level ) / _scatter.CellFov;

	/// <summary>
	/// Null where nothing is scattered over a terrain, or what it's scattered by isn't read. The ground is <paramref name="patches"/>, or read
	/// where those aren't given.
	/// </summary>
	public static TerrainScatterer Read( AssetDatabase db, string terrainName, string levelName, ScatterQuality quality, IReadOnlyList<TerrainPatch> patches = null )
	{
		var terrain = db.GetPartition( terrainName )?.Root;
		if ( db.Formats.TerrainScatter?.Read( db, terrainName, quality ) is not { } scatter ) return null;
		if ( db.Formats.TerrainCombinations is not { } combinations || terrain?["TerrainLayerCombinationsResource"] is not ulong rid || !db.ResByRid.TryGetValue( rid, out var res ) ) return null;
		db.Formats.Materials.LoadShaders( db, levelName );

		var tree = TerrainReader.Tree( db, terrainName, true );
		var decals = db.Formats.TerrainDecals?.Read( db, terrainName )?.Flat ?? Array.Empty<TerrainDecal>();
		combinations.Read( db.GetResData( res ), out var growths );
		var layers = scatter.Meshes.Select( m => m.Layer ).ToHashSet();
		if ( TerrainGrowth.Read( db, tree, growths, decals, layers ) is not { } growth ) return null;
		return new TerrainScatterer( scatter, growth, new TerrainDrape( patches ?? TerrainReader.Read( db, terrainName ) ), tree.MaskArea );
	}

	/// <summary>
	/// What stands in one of a level's squares, by its place among them. Reads nothing but what it was made with, so any number of threads
	/// can ask at once.
	/// </summary>
	public List<Growth> Grow( int level, int x, int z )
	{
		var result = new List<Growth>();
		var here = _scatter.Meshes.Where( m => level >= m.FirstLevel && level < m.FirstLevel + m.Levels ).ToList();
		float size = SizeOf( level ), left = _area.X + x * size, near = _area.Z + z * size;
		if ( here.Count == 0 || x < 0 || z < 0 || x >= 1 << level || z >= 1 << level ) return result;

		var patches = _growth.Over( left, near, size, _scatter.MaskSamples, here.Select( m => m.Layer ) );
		foreach ( var mesh in here )
		{
			if ( !patches.TryGetValue( mesh.Layer, out var patch ) ) continue;
			var tiles = new Growth[Math.Max( 1, mesh.TileWeights.Count )];
			Scatter( mesh, level, left, near, size, patch, tiles );
			result.AddRange( tiles.Where( t => t is not null ) );
		}
		return result;
	}

	// How many a mesh's squares of a level add to a square metre: with them there are four times as many as with the level before alone.
	// The lists ask for more pictures of far trees than could be drawn, which the engine leaves out: a square has no more of those than
	// its mask has samples.
	float Added( ScatteredMesh mesh, int level )
	{
		int left = mesh.FirstLevel + mesh.Levels - 1 - level;
		float with = mesh.Density / (1 << 2 * left), added = level == mesh.FirstLevel ? with : with * 0.75f, most = _scatter.MaskSamples / SizeOf( level );
		return mesh.FacesCamera ? Math.Min( added, most * most ) : added;
	}

	void Scatter( ScatteredMesh mesh, int level, float left, float near, float size, TerrainGrowth.Patch patch, Growth[] tiles )
	{
		// An even grid over the whole world, each of its places in the square its middle is in.
		float apart = 1 / MathF.Sqrt( Added( mesh, level ) );
		int side = _scatter.MaskSamples;
		int First( float at ) => (int)MathF.Ceiling( at / apart - 0.5f );
		for ( int j = First( near ), lastJ = First( near + size ); j < lastJ; j++ )
			for ( int i = First( left ), lastI = First( left + size ); i < lastI; i++ )
			{
				var chance = new Chance( i, j, mesh.Id * 32 + (uint)level );
				float x = (i + 0.5f + (chance.Next() - 0.5f) * mesh.Jitter) * apart, z = (j + 0.5f + (chance.Next() - 0.5f) * mesh.Jitter) * apart;
				float mask = Sample( patch.Mask, side, (x - left) / size, (z - near) / size );
				float grown = mesh.MostMask > mesh.LeastMask ? Math.Clamp( (mask - mesh.LeastMask) / (mesh.MostMask - mesh.LeastMask), 0, 1 ) : mask > mesh.LeastMask ? 1 : 0;
				if ( chance.Next() >= grown || _ground.Ground( x, z ) is not { } ground ) continue;

				float big = grown + (chance.Next() - grown) * mesh.ScaleRandomness, scale = Sample( patch.Scale, side, (x - left) / size, (z - near) / size );
				Vector2 full = mesh.LeastScale + (mesh.MostScale - mesh.LeastScale) * big, sized = full * (mesh.EdgeScale + (new Vector2( 1, 1 ) - mesh.EdgeScale) * grown) * scale;
				float turn = chance.Next() * MathF.PI * 2;
				var forward = new Vector3( MathF.Sin( turn ), 0, MathF.Cos( turn ) );
				var downhill = new Vector3( ground.Normal.x, 0, ground.Normal.z );
				if ( mesh.FacesDownhill > 0 && downhill.Length > 0.01f )
				{
					var towards = forward + (downhill.Normal - forward) * mesh.FacesDownhill;
					if ( towards.Length > 0.01f ) forward = towards.Normal;
				}
				var up = mesh.Stance == ScatterStance.Leaning ? ground.Normal : new Vector3( 0, 1, 0 );
				forward = (forward - up * Vector3.Dot( forward, up )).Normal;

				int tile = 0;
				if ( tiles.Length > 1 )
				{
					float picked = chance.Next() * mesh.TileWeights[^1];
					while ( tile < tiles.Length - 1 && picked >= mesh.TileWeights[tile] ) tile++;
				}
				if ( sized.x <= 0 || sized.y <= 0 ) continue;
				tiles[tile] ??= new Growth( mesh, tile, new() );
				tiles[tile].Places.Add( new Place( new Vector3( x, ground.Height, z ), up, forward, sized.x, sized.y ) );
			}
	}

	// Between the samples round a place, the outermost going on to the edge.
	static float Sample( float[] samples, int side, float u, float v )
	{
		(u, v) = (Math.Clamp( u * side - 0.5f, 0, side - 1 ), Math.Clamp( v * side - 0.5f, 0, side - 1 ));
		int i = Math.Min( (int)u, side - 2 ), j = Math.Min( (int)v, side - 2 ), at = j * side + i;
		(u, v) = (u - i, v - j);
		float low = samples[at] + (samples[at + 1] - samples[at]) * u, high = samples[at + side] + (samples[at + side + 1] - samples[at + side]) * u;
		return low + (high - low) * v;
	}

	/// <summary>Numbers from 0 to 1 that are always the same for a place in a mesh's grid.</summary>
	struct Chance( int x, int z, uint seed )
	{
		uint _state = Mixed( Mixed( Mixed( seed + 0x9E3779B9 ) ^ (uint)x ) ^ (uint)z );

		public float Next()
		{
			_state += 0x9E3779B9;
			return (Mixed( _state ) >> 8) / (float)(1 << 24);
		}

		static uint Mixed( uint h )
		{
			h = (h ^ h >> 16) * 0x85EBCA6B;
			h = (h ^ h >> 13) * 0xC2B2AE35;
			return h ^ h >> 16;
		}
	}
}
