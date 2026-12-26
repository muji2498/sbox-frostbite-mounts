using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.IO;
using Frostbite.Levels;

namespace Frostbite.Fb2013;

/// <summary>
/// What's scattered over a terrain as this generation keeps it: a list for each of its layers, in the resource that says how
/// the terrain is drawn. Based on Rime's visual terrain reader.
/// </summary>
public class TerrainScatterReader : ITerrainScatterReader
{
	const string Resource = "VisualResource";

	// The game's settings, low to ultra.
	const int Qualities = 4;

	// How many the engine makes room for, and how the ground and its texture are cut up: what lies between the samples and the layers.
	protected virtual int GroundSize => 3 * sizeof( int ) + 3 * sizeof( float ) + 2 * sizeof( int ) + 6 * sizeof( float ) + sizeof( int );

	// What's between a mesh's variation and its number.
	protected virtual int VariationEndSize => 0;

	// How a mesh bends in the wind, before its last level of detail.
	protected virtual int BendSize => 4 * sizeof( float );

	// What follows a layer's meshes.
	protected virtual int LayerEndSize => 0;

	public TerrainScatter Read( AssetDatabase db, string terrainName, ScatterQuality quality )
	{
		if ( db.GetPartition( terrainName )?.Root?[Resource] is not ulong rid || !db.ResByRid.TryGetValue( rid, out var res ) ) return null;
		var data = new DataReader( db.GetResData( res ) );
		data.Position += Qualities * sizeof( float ); // how many more there are at each setting than at the lowest
		float fov = data.ReadSingle();
		int samples = data.ReadInt32();
		data.Position += GroundSize;

		var meshes = new List<ScatteredMesh>();
		int layers = data.ReadInt32();
		for ( int layer = 0; layer < layers; layer++ )
		{
			for ( int count = data.ReadInt32(); count > 0; count-- )
				if ( ReadMesh( data, layer, (int)quality ) is { } mesh ) meshes.Add( mesh );
			data.Position += LayerEndSize;
		}
		return meshes.Count > 0 && fov > 0 && samples > 0 ? new TerrainScatter( fov, samples, meshes ) : null;
	}

	// Null for one that isn't drawn at this setting.
	ScatteredMesh ReadMesh( DataReader data, int layer, int quality )
	{
		T PerQuality<T>( Func<T> read ) => Enumerable.Range( 0, Qualities ).Select( _ => read() ).ToArray()[quality];
		Vector2 Pair() => new( data.ReadSingle(), data.ReadSingle() );

		var name = data.ReadNullTerminatedString();
		data.ReadUInt64(); // the mesh's resource
		uint variation = data.ReadUInt32();
		data.Position += VariationEndSize;
		uint id = data.ReadUInt32();
		float density = PerQuality( data.ReadSingle );
		float jitter = data.ReadSingle(), leastMask = data.ReadSingle(), mostMask = data.ReadSingle();
		var (leastScale, mostScale, edgeScale) = (Pair(), Pair(), Pair());
		float randomness = data.ReadSingle(), wind = data.ReadSingle();
		data.Position += BendSize + sizeof( byte ); // and its last level of detail
		bool drawn = PerQuality( data.ReadBool );
		int levels = PerQuality( data.ReadInt32 );
		bool shadows = PerQuality( data.ReadBool );
		float shadowReach = PerQuality( data.ReadSingle );
		int across = data.ReadInt32(), down = data.ReadInt32();
		var weights = new uint[across * down > 1 ? across * down : 0];
		for ( int i = 0; i < weights.Length; i++ ) weights[i] = data.ReadUInt32();
		if ( weights.Length > 0 ) data.ReadUInt32(); // the last of them again
		int first = data.ReadByte(), rotation = data.ReadByte(), stance = data.ReadByte();
		float downhill = data.ReadSingle();
		bool facing = data.ReadBool();
		data.ReadByte(); // what the engine hands its shader for each
		bool rests = data.ReadBool();

		if ( !drawn || density <= 0 || levels <= 0 ) return null;
		return new ScatteredMesh
		{
			Layer = layer, Mesh = name.ToLowerInvariant(), Variation = variation, Id = id,
			Density = density, FirstLevel = first, Levels = levels, Jitter = jitter, LeastMask = leastMask, MostMask = mostMask,
			LeastScale = leastScale, MostScale = mostScale, EdgeScale = edgeScale, ScaleRandomness = randomness,
			Stance = (ScatterStance)stance, FacesDownhill = rotation == TowardsSlope ? downhill : 0, FacesCamera = facing, RestsOnGround = rests,
			Wind = wind, CastsShadows = shadows, ShadowReach = shadowReach,
			TilesAcross = Math.Max( 1, across ), TilesDown = Math.Max( 1, down ), TileWeights = weights,
		};
	}

	const int TowardsSlope = 1;
}
