using System.Collections.Generic;

namespace Frostbite.Levels;

/// <summary>How much of what's scattered over the ground is drawn, by the game's own settings.</summary>
public enum ScatterQuality { Low, Medium, High, Ultra }

/// <summary>How a scattered mesh stands on a slope: upright, leaning with the ground, or upright with its foot slanted along the ground.</summary>
public enum ScatterStance { Upright, Leaning, Slanted }

/// <summary>What's scattered over a terrain's ground.</summary>
/// <param name="CellFov">A square of the ground has its meshes while its side is at least this share of how far off it is.</param>
/// <param name="MaskSamples">The samples along a square's side that say how thickly they grow there.</param>
public sealed record TerrainScatter( float CellFov, int MaskSamples, IReadOnlyList<ScatteredMesh> Meshes );

/// <summary>
/// A mesh scattered over the ground wherever one of a terrain's layers is: grass, plants, stones, litter, or pictures of trees seen from afar.
/// </summary>
public sealed record ScatteredMesh
{
	/// <summary>The terrain layer it's scattered on.</summary>
	public int Layer { get; init; }
	public string Mesh { get; init; }
	/// <summary>The name hash of the object variation it's drawn as; 0 for the mesh's own look.</summary>
	public uint Variation { get; init; }
	/// <summary>Its number among all the terrain's.</summary>
	public uint Id { get; init; }

	/// <summary>How many there are to a square metre where the layer is whole.</summary>
	public float Density { get; init; }
	/// <summary>
	/// The squares it's scattered in: those of this many levels, from the first on. The terrain is halved once for each level, so
	/// the first says how far off it's seen, and those after it add more of it closer by.
	/// </summary>
	public int FirstLevel { get; init; }
	public int Levels { get; init; }

	/// <summary>How far each is moved from its place in an even grid, as a share of what's between them.</summary>
	public float Jitter { get; init; }
	/// <summary>It grows from where its layer's mask is over the least, and as thickly as it does anywhere from the most on.</summary>
	public float LeastMask { get; init; }
	public float MostMask { get; init; }

	/// <summary>How wide and how high it is, between these.</summary>
	public Vector2 LeastScale { get; init; }
	public Vector2 MostScale { get; init; }
	/// <summary>How much of that size it has at the edge of where it grows.</summary>
	public Vector2 EdgeScale { get; init; }
	/// <summary>How much of its size is by chance; the rest follows its layer's mask.</summary>
	public float ScaleRandomness { get; init; }

	public ScatterStance Stance { get; init; }
	/// <summary>How much it's turned to face down the slope it's on, 0 to 1; the rest is by chance.</summary>
	public float FacesDownhill { get; init; }
	/// <summary>Whether it's a picture that always faces the camera.</summary>
	public bool FacesCamera { get; init; }
	/// <summary>Whether its lowest point is put on the ground, not its origin.</summary>
	public bool RestsOnGround { get; init; }

	/// <summary>How much it sways in the wind.</summary>
	public float Wind { get; init; }
	public bool CastsShadows { get; init; }
	/// <summary>How far from the camera it casts them, in metres.</summary>
	public float ShadowReach { get; init; }

	/// <summary>The pictures side by side in its textures, each drawn with one of them, and how often each is: running totals.</summary>
	public int TilesAcross { get; init; } = 1;
	public int TilesDown { get; init; } = 1;
	public IReadOnlyList<uint> TileWeights { get; init; } = System.Array.Empty<uint>();
}

public interface ITerrainScatterReader
{
	// What's scattered over a terrain at one of the game's settings; null where nothing is.
	TerrainScatter Read( AssetDatabase db, string terrainName, ScatterQuality quality );
}
