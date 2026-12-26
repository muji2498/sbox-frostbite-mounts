using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Frostbite.Levels;

namespace Frostbite.Fb2013;

/// <summary>
/// The shaders a terrain's layers are drawn with as this generation keeps them: for each set of layers that meet somewhere, those that
/// say what grows there, those that draw it from afar and those that draw it close to the camera.
/// </summary>
public class TerrainCombinationReader : ITerrainCombinationReader
{
	public List<TerrainLayers.Combination> Read( byte[] data, out List<TerrainLayers.Growth> growths )
	{
		using var reader = new BinaryReader( new MemoryStream( data ) );
		growths = new();
		var grown = new HashSet<string>();
		var found = new Dictionary<string, TerrainLayers.Combination>();
		ReadText( reader ); // the shader for ground without layers
		ReadFlags( reader );
		for ( int sets = reader.ReadInt32(); sets > 0; sets-- )
		{
			var layers = ReadBytes( reader );
			int count = reader.ReadInt32();
			reader.ReadByte(); // the last level its masks are made at
			for ( ; count > 0; count-- )
			{
				var (masks, outputs, shader) = (ReadBytes( reader ), ReadBytes( reader ), ReadText( reader ));
				reader.ReadByte(); // level
				if ( shader.Length > 0 && grown.Add( shader ) ) growths.Add( new TerrainLayers.Growth( shader, layers, masks, outputs ) );
			}
			foreach ( var far in ReadFar( reader ) ) found.TryAdd( far.Shader, far );
			SkipRaised( reader );
			for ( count = reader.ReadInt32(); count > 0; count-- )
			{
				var masks = ReadBytes( reader );
				var shader = ReadText( reader );
				reader.ReadInt16(); // its level, and how many of its layers it draws without the far look
				found.TryAdd( shader, new TerrainLayers.Combination( shader, masks, true ) );
			}
		}
		return found.Values.ToList();
	}

	// What's said of the ground as a whole.
	protected virtual void ReadFlags( BinaryReader reader ) => reader.ReadByte(); // whether it can be blown up

	// Between the shaders that draw a set of layers from afar and close up, those that raise the ground, where the generation has them.
	protected virtual void SkipRaised( BinaryReader reader ) { }

	protected static List<TerrainLayers.Combination> ReadFar( BinaryReader reader )
	{
		var far = new List<TerrainLayers.Combination>();
		for ( int count = reader.ReadInt32(); count > 0; count-- )
		{
			reader.ReadInt32(); // whether it draws them all, the first of them or more over those
			var masks = ReadBytes( reader );
			far.Add( new TerrainLayers.Combination( ReadText( reader ), masks, false ) );
		}
		return far;
	}

	static string ReadText( BinaryReader reader )
	{
		var text = new StringBuilder();
		for ( byte c; (c = reader.ReadByte()) != 0; ) text.Append( (char)c );
		return text.ToString();
	}

	static byte[] ReadBytes( BinaryReader reader ) => reader.ReadBytes( reader.ReadInt32() );
}
