using System;

namespace Frostbite.Levels;

/// <summary>
/// A placed mesh's part of a lightmap, as wide and high as the scale of it, from the offset.
/// </summary>
public readonly record struct LightmapPlace( Vector2 Scale, Vector2 Offset );

/// <summary>
/// The light baked onto the surfaces of a level's meshes: textures they share, by their names. Brightness is in red, in
/// sixteenths. Shares has how much of it is blue in red and how much is red in green, the rest being green. Direction is
/// which way it comes from, from -1 to 1 along the level's z, y and x, and in alpha the share a
/// flat surface gets of it by the way it faces, which the brightness already has in it. Sky, null without one, is how much of the sky a surface sees, in red.
/// Without Shares, Brightness is the light in its colours as it is, and Direction is along the level's x, y and z.
/// </summary>
public sealed class LevelLightmap
{
	public string Brightness { get; init; }
	public string Shares { get; init; }
	public string Direction { get; init; }
	public string Sky { get; init; }

	/// <summary>How many placed meshes have a place in it.</summary>
	public int Count { get; init; }

	readonly Func<string, Matrix, LightmapPlace?> _placeOf;

	public LevelLightmap( Func<string, Matrix, LightmapPlace?> placeOf ) => _placeOf = placeOf;

	/// <summary>The place of a mesh by where in the level it stands; null for one that isn't in it.</summary>
	public LightmapPlace? PlaceOf( string mesh, Matrix transform ) => _placeOf( mesh, transform );
}
