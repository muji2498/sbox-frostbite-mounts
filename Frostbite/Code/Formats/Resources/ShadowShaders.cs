
namespace Frostbite.Resources;

/// <summary>
/// Sections drawn as a shadow multiplied over what's below them.
/// </summary>
public static class ShadowShaders
{
	public static bool Of( ShaderWords words, string[] graphs, int materialId ) =>
		materialId >= 0 && materialId < graphs.Length && ShaderWords.Names( graphs[materialId], words.Shadow );
}
