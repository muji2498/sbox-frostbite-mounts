using System;
using System.Collections.Generic;

namespace FrostbiteMounts;

/// <summary>
/// The rays a light probe casts, and how much each counts toward every direction the probe stores: the engine's
/// octahedral tiles, 8 texels across for irradiance and 16 for distance. Probes take turns between a few turned copies
/// of the rays, so over several updates they look everywhere.
/// </summary>
sealed class FrostbiteProbeRays
{
	public const int Count = 64;
	public const int Sets = 12;
	public const int LightTile = 8, DistanceTile = 16;

	// How narrowly a distance texel looks, as the engine's own bakes do, and the least share of a ray that counts there.
	const float DistanceSharpness = 50;
	const float LeastShare = 0.005f;

	static readonly FrostbiteProbeRays[] All = new FrostbiteProbeRays[Sets];

	public Vector3[] Directions { get; private init; }

	/// <summary>Each irradiance texel's weights, Count a texel, adding up to one.</summary>
	public float[] Light { get; private init; }

	/// <summary>Each distance texel's rays that count for something: First[texel] up to First[texel + 1] in Ray and Weight.</summary>
	public int[] First { get; private init; }
	public int[] Ray { get; private init; }
	public float[] Weight { get; private init; }

	public static FrostbiteProbeRays Set( int index ) => All[index % Sets] ??= Make( index % Sets );

	/// <summary>A texel's direction in the world. The engine looks a probe up by the direction facing away from the one it wants.</summary>
	public static Vector3 Texel( int x, int y, int tile )
	{
		float ox = (x + 0.5f) / tile * 2 - 1, oy = (y + 0.5f) / tile * 2 - 1;
		float z = 1 - MathF.Abs( ox ) - MathF.Abs( oy );
		if ( z < 0 ) (ox, oy) = ((1 - MathF.Abs( oy )) * (ox >= 0 ? 1 : -1), (1 - MathF.Abs( ox )) * (oy >= 0 ? 1 : -1));
		return -new Vector3( ox, oy, z ).Normal;
	}

	/// <summary>The texel of a tile that holds a direction.</summary>
	public static int TexelOf( Vector3 direction, int tile )
	{
		var d = -direction;
		float sum = MathF.Abs( d.x ) + MathF.Abs( d.y ) + MathF.Abs( d.z );
		float ox = d.x / sum, oy = d.y / sum;
		if ( d.z < 0 ) (ox, oy) = ((1 - MathF.Abs( oy )) * (ox >= 0 ? 1 : -1), (1 - MathF.Abs( ox )) * (oy >= 0 ? 1 : -1));
		int x = Math.Clamp( (int)((ox * 0.5f + 0.5f) * tile), 0, tile - 1 ), y = Math.Clamp( (int)((oy * 0.5f + 0.5f) * tile), 0, tile - 1 );
		return y * tile + x;
	}

	static FrostbiteProbeRays Make( int set )
	{
		var turn = Rotation.From( set * 47f, set * 137.5f, set * 83f );
		var directions = new Vector3[Count];
		float golden = MathF.PI * (3 - MathF.Sqrt( 5 ));
		for ( int i = 0; i < Count; i++ )
		{
			float z = 1 - (i + 0.5f) * 2 / Count, r = MathF.Sqrt( 1 - z * z );
			directions[i] = turn * new Vector3( MathF.Cos( golden * i ) * r, MathF.Sin( golden * i ) * r, z );
		}

		var light = Weights( directions, LightTile, 1 );
		var distance = Weights( directions, DistanceTile, DistanceSharpness );
		int texels = DistanceTile * DistanceTile;
		var first = new int[texels + 1];
		var rays = new List<int>();
		var weights = new List<float>();
		for ( int t = 0; t < texels; t++ )
		{
			float total = 0;
			for ( int r = 0; r < Count; r++ ) if ( distance[t * Count + r] > LeastShare ) total += distance[t * Count + r];
			for ( int r = 0; r < Count; r++ )
				if ( distance[t * Count + r] > LeastShare ) { rays.Add( r ); weights.Add( distance[t * Count + r] / total ); }
			first[t + 1] = rays.Count;
		}
		return new FrostbiteProbeRays { Directions = directions, Light = light, First = first, Ray = rays.ToArray(), Weight = weights.ToArray() };
	}

	// The rays' shares of each texel, by how near they look to it, measured against the nearest so that one always counts.
	// A tile's edges meet themselves: texels that mirror each other there share what they hold.
	static float[] Weights( Vector3[] directions, int tile, float sharpness )
	{
		var own = new float[tile * tile * Count];
		for ( int t = 0; t < tile * tile; t++ )
		{
			var facing = Texel( t % tile, t / tile, tile );
			float best = 0, total = 0;
			foreach ( var d in directions ) best = MathF.Max( best, Vector3.Dot( facing, d ) );
			for ( int r = 0; r < Count; r++ )
			{
				float w = MathF.Pow( MathF.Max( Vector3.Dot( facing, directions[r] ), 0 ) / best, sharpness );
				own[t * Count + r] = w;
				total += w;
			}
			for ( int r = 0; r < Count; r++ ) own[t * Count + r] /= total;
		}

		var shared = new float[own.Length];
		int last = tile - 1;
		for ( int t = 0; t < tile * tile; t++ )
		{
			int x = t % tile, y = t / tile;
			bool onX = x == 0 || x == last, onY = y == 0 || y == last;
			int mirror = onX || onY ? (onX ? last - y : y) * tile + (onY ? last - x : x) : t;
			for ( int r = 0; r < Count; r++ )
				shared[t * Count + r] = onX && onY
					? (own[r] + own[last * Count + r] + own[last * tile * Count + r] + own[(last * tile + last) * Count + r]) / 4
					: (own[t * Count + r] + own[mirror * Count + r]) / 2;
		}
		return shared;
	}
}
