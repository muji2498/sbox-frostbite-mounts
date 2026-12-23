namespace Frostbite.Fb2017;

/// <summary>
/// The late Frostbite 3 generation: STAR WARS Battlefront II, BFV.
/// </summary>
public static class Fb2017Formats
{
	public static readonly FrostbiteFormats Default = new()
	{
		FileSystem = source => new ManifestFileSystem( source ),
		Mesh = new Fb2017MeshSetReader(),
		Texture = new Fb2017TextureReader(),
		Materials = new ShaderBlockDepotMaterials(),
	};
}
