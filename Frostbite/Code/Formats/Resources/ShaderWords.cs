using System;

namespace Frostbite.Resources;

/// <summary>
/// Words in shader graph names that say how a section is drawn.
/// </summary>
public sealed record ShaderWords
{
	public static readonly ShaderWords Default = new();

	public string[] Glass { get; init; } = { "glass", "window" };

	// Cracks shown as a pane is damaged; drawn, they'd cover every window.
	public string[] Cracks { get; init; } = { "glass_broken", "glass_cracked", "windowbroken" };

	// Debris and lamps' covers (emissive graphs) aren't windows.
	public string[] NotGlass { get; init; } = { "shards", "emissive" };

	public string[] Cutout { get; init; } = { "alphatest" };
	public string[] Shadow { get; init; } = { "shadow" };

	// Graphs that sample the section's own maps with its second UVs.
	public string[] SheetOnSecondUv { get; init; } = System.Array.Empty<string>();

	// Whether a graph's file name contains any of the words.
	public static bool Names( string graph, string[] words )
	{
		if ( string.IsNullOrEmpty( graph ) ) return false;
		var name = graph.AsSpan( graph.LastIndexOf( '/' ) + 1 );
		foreach ( var word in words )
			if ( name.Contains( word, StringComparison.OrdinalIgnoreCase ) ) return true;
		return false;
	}
}
