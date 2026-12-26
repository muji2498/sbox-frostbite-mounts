using Frostbite.Fb2013;

namespace Frostbite.Fb2014;

/// <summary>
/// The 2014 decals of a terrain: 2013's, each block naming another shader, which is left empty, and the places of the water's
/// vertices kept in full.
/// </summary>
public sealed class Fb2014TerrainDecalReader : TerrainDecalReader
{
	protected override int MoreShaders => 1;
	protected override bool WaterInFull => true;
}
