using System.Collections.Generic;

namespace Frostbite.Levels;

/// <summary>
/// What's drawn over a terrain's ground: its roads and what's painted on them, tracks, puddles and the wet edge of its water.
/// </summary>
/// <param name="Near">The decals as they lie on the ground, each triangle following it.</param>
/// <param name="Flat">The same seen from above, their heights all 0, as they're drawn into the ground's own textures.</param>
/// <param name="Water">The surfaces of its rivers and lakes.</param>
/// <param name="Reach">How far from the camera the near ones are drawn, in metres.</param>
public sealed record TerrainDecals( IReadOnlyList<TerrainDecal> Near, IReadOnlyList<TerrainDecal> Flat, IReadOnlyList<TerrainDecal> Water, float Reach );

/// <summary>
/// A part of a terrain's decals drawn by one shader.
/// </summary>
/// <param name="Shader">Its shader's name.</param>
/// <param name="Scatter">The shader that keeps what grows on the ground from growing through it; empty where it may.</param>
public sealed record TerrainDecal( string Shader, string Scatter, TerrainDecalVertex[] Vertices, int[] Indices );

/// <summary>A vertex of a decal, in the world's metres. Its mask is what's painted over the decal: how much there is of it, mostly.</summary>
public readonly record struct TerrainDecalVertex( Vector3 Position, Vector3 Normal, Vector3 Tangent, Vector2 Uv, Vector4 Mask );

public interface ITerrainDecalReader
{
	// A terrain's decals; null where it has none.
	TerrainDecals Read( AssetDatabase db, string terrainName );
}
