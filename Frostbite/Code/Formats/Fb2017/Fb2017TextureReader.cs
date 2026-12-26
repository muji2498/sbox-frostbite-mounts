using Frostbite.Resources;

namespace Frostbite.Fb2017;

/// <summary>
/// The late Frostbite 3 texture header.
/// </summary>
public sealed class Fb2017TextureReader : TextureReader
{
	public override uint ResType => 0x6BDE20BA;

	protected override int Flags => 20;

	protected override void MapFormat( TextureResource t ) => RenderFormats.Map( t );
}
