namespace Frostbite.Dxbc;

/// <summary>
/// What a surface's shader gives, as expressions read back out of the targets its engine packs them in: -1 where it
/// doesn't give one.
/// </summary>
public sealed class GBufferTargets
{
	// Linear.
	public int[] Albedo = { -1, -1, -1 };
	// In Frostbite's world axes.
	public int[] Normal = { -1, -1, -1 };
	// Light it gives off, with the light the scene casts on it left out.
	public int[] Emission;
	public int Smoothness = -1, Metalness = -1, Occlusion = -1;
	// Drawn over what's behind it (a decal pass), by this much.
	public int Coverage = -1;
	public bool Blended;
	// How much of what's behind it shows through, where that isn't just what it leaves uncovered (glass, a stain).
	public int Through = -1;
}
