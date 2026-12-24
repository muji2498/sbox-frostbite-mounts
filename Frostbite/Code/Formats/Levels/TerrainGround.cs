using System;
using System.Collections.Generic;
using System.Linq;

namespace Frostbite.Levels;

/// <summary>
/// What colour the ground is, for what takes some of its own from the ground it stands on.
/// </summary>
public static class TerrainGround
{
	// Samples along the terrain's side.
	const int Side = 256;

	/// <summary>
	/// The mean colour, linear, of the ground where each of some layers is: that of all the layers drawn there, each over those below as
	/// far as its mask says, by what each of their textures' channels come to (<paramref name="means"/>). Empty where the source doesn't
	/// keep what the ground is drawn with; a layer that's nowhere is left out.
	/// </summary>
	public static Dictionary<int, Vector3> Under( AssetDatabase db, string terrainName, string levelName, IEnumerable<int> layers, Func<string, float[]> means )
	{
		var result = new Dictionary<int, Vector3>();
		var wanted = layers.Select( l => (byte)l ).Distinct().ToArray();
		if ( TerrainLayers.Read( db, terrainName, levelName ) is not { } drawn ) return result;
		var looks = drawn.Layers.ToDictionary( l => (byte)l.Index );
		if ( TerrainLayerMap.Read( TerrainReader.Tree( db, terrainName, true ), wanted.Union( looks.Keys ) ) is not { } map ) return result;

		int kinds = map.Layers.Length;
		// How much of each layer shows where a wanted one is, and the colour laid over them there.
		var shown = wanted.Select( _ => new float[kinds] ).ToArray();
		var over = new Vector3[wanted.Length];
		var sum = new float[wanted.Length];
		var masks = new float[kinds];
		var shares = new float[kinds];
		var slots = wanted.Select( l => Array.IndexOf( map.Layers, l ) ).ToArray();
		for ( int j = 0; j < Side; j++ )
			for ( int i = 0; i < Side; i++ )
			{
				float x = map.Area.X + (i + 0.5f) / Side * map.Area.Size, z = map.Area.Z + (j + 0.5f) / Side * map.Area.Size;
				map.At( x, z, masks, out _ );
				if ( !slots.Any( s => s >= 0 && masks[s] > 0 ) ) continue;
				float left = 1;
				for ( int k = kinds - 1; k >= 0; k-- )
				{
					shares[k] = looks.ContainsKey( map.Layers[k] ) ? left * masks[k] : 0;
					left -= shares[k];
				}
				var color = map.ColorAt( x, z );
				for ( int w = 0; w < wanted.Length; w++ )
				{
					if ( slots[w] < 0 || masks[slots[w]] is not (> 0 and var much) ) continue;
					for ( int k = 0; k < kinds; k++ ) shown[w][k] += shares[k] * much;
					over[w] += color * much;
					sum[w] += much;
				}
			}

		for ( int w = 0; w < wanted.Length; w++ )
		{
			float all = shown[w].Sum();
			if ( all <= 0 ) continue;
			var color = Vector3.Zero;
			for ( int k = 0; k < kinds; k++ )
				if ( shown[w][k] > 0 ) color += TerrainLayers.ColorOf( looks[map.Layers[k]], over[w] / sum[w], means ) * (shown[w][k] / all);
			result[wanted[w]] = color;
		}
		return result;
	}
}
