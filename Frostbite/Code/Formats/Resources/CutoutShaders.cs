
namespace Frostbite.Resources;

/// <summary>
/// Sections drawn cut out by their colour map's alpha.
/// </summary>
public static class CutoutShaders
{
	public static bool Of( ShaderWords words, string[] graphs, int materialId ) =>
		materialId >= 0 && materialId < graphs.Length && ShaderWords.Names( graphs[materialId], words.Cutout );
}
