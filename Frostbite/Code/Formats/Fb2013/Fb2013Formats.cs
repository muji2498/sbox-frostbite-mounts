namespace Frostbite.Fb2013;

/// <summary>
/// The early Frostbite 3 generation: BF4, BF Hardline, PvZ GW.
/// </summary>
public static class Fb2013Formats
{
	public static readonly FrostbiteFormats Default = new()
	{
		FileSystem = source => new SuperBundleFileSystem( source ),
		Mesh = new Fb2013MeshSetReader(),
		Texture = new Fb2013TextureReader(),
		Materials = new MeshVariationMaterials(),
		BakedLight = new EnlightenReader(),
		TerrainCombinations = new TerrainCombinationReader(),
		TerrainDecals = new TerrainDecalReader(),
		TerrainScatter = new TerrainScatterReader(),
		Collision = new CollisionReader(),
		Structures = new StructureReader(),
	};
}
