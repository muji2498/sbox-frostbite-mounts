using System.IO;
using Frostbite.Fb2013;

namespace Frostbite.Fb2014;

/// <summary>
/// The 2014 shaders of a terrain's layers: 2013's with another flag, and the shaders that raise the ground of the layers that do so,
/// listed as those that draw it from afar.
/// </summary>
public sealed class Fb2014TerrainCombinationReader : TerrainCombinationReader
{
	protected override void ReadFlags( BinaryReader reader )
	{
		reader.ReadByte();
		base.ReadFlags( reader );
	}

	protected override void SkipRaised( BinaryReader reader ) => ReadFar( reader );
}
