using System;

namespace Frostbite.Resources;

/// <summary>
/// Sections drawn as window glass.
/// </summary>
public static class GlassShaders
{
	public enum Kind { None, Pane, Cracks }

	// The shader graph each of a mesh's materials uses, by material id (null where one names none), with an object
	// variation's in place of its own.
	public static string[] GraphsOf( AssetDatabase db, string mesh, uint variation = 0 )
	{
		var materials = db.Ebx.ContainsKey( mesh ) ? db.GetPartition( mesh )?.Root?.GetArray( "Materials" ) : null;
		if ( materials is null ) return Array.Empty<string>();
		var graphs = new string[materials.Count];
		for ( int i = 0; i < graphs.Length; i++ )
		{
			var material = variation == 0 ? Ebx.EbxObject.From( materials[i] ) : db.Formats.Materials.DrawnMaterial( db, mesh, i, variation );
			if ( (material?["Shader"] as Ebx.EbxObject)?["Shader"] is Ebx.EbxPointer { External: { } graph } )
				graphs[i] = db.ResolveFileGuid( graph.FileGuid, "" );
		}
		return graphs;
	}

	public static Kind Of( ShaderWords words, string[] graphs, int materialId ) => materialId >= 0 && materialId < graphs.Length ? Of( words, graphs[materialId] ) : Kind.None;

	public static Kind Of( ShaderWords words, string graph )
	{
		if ( ShaderWords.Names( graph, words.Cracks ) ) return Kind.Cracks;
		if ( ShaderWords.Names( graph, words.NotGlass ) ) return Kind.None;
		return ShaderWords.Names( graph, words.Glass ) ? Kind.Pane : Kind.None;
	}
}
