using Frostbite.Fb2013;

namespace Frostbite.Fb2014;

/// <summary>
/// The middle Frostbite 3 generation: PvZ GW2.
/// </summary>
public static class Fb2014Formats
{
	public static readonly FrostbiteFormats Default = Fb2013Formats.Default with
	{
		Mesh = new Fb2014MeshSetReader(),
		Texture = new Fb2014TextureReader(),
		BakedLight = new Fb2014EnlightenReader(),
		TerrainTree = new( MaskRootAt: 56, CoverageLevelsAt: 52, ColorFormat: 54 ),
		TerrainCombinations = new Fb2014TerrainCombinationReader(),
		TerrainDecals = new Fb2014TerrainDecalReader(),
		TerrainScatter = new Fb2014TerrainScatterReader(),
		Collision = new Fb2014CollisionReader(),
	};
}
