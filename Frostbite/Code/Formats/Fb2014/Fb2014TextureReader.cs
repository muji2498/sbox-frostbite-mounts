using Frostbite.Resources;

namespace Frostbite.Fb2014;

/// <summary>
/// The 2014 texture header: 2013's, but for the resource's type, the formats' numbers and a field before the group's name.
/// </summary>
public sealed class Fb2014TextureReader : TextureReader
{
	public override uint ResType => 0x6BDE20BA;

	protected override int Group => 12;

	protected override void MapFormat( TextureResource t ) => RenderFormats.Map( t );
}
