using Frostbite.Fb2013;

namespace Frostbite.Fb2014;

/// <summary>
/// The 2014 list of what's scattered over a terrain: 2013's with more said of the ground, two flags and how far off it
/// dissolves for each mesh, and whether each layer raises the ground.
/// </summary>
public sealed class Fb2014TerrainScatterReader : TerrainScatterReader
{
	protected override int GroundSize => 4 * sizeof( int ) + 3 * sizeof( float ) + sizeof( byte ) + 7 * sizeof( float ) + 4 * sizeof( int )
		+ 6 * sizeof( float ) + sizeof( byte ) + sizeof( int );
	protected override int VariationEndSize => 2 * sizeof( bool );
	protected override int BendSize => base.BendSize + sizeof( float );
	protected override int LayerEndSize => sizeof( bool );
}
