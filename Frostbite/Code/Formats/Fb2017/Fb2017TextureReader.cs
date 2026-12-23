using Frostbite.Resources;

namespace Frostbite.Fb2017;

/// <summary>
/// The late Frostbite 3 texture header.
/// </summary>
public sealed class Fb2017TextureReader : TextureReader
{
	public override uint ResType => 0x6BDE20BA;

	protected override int Flags => 20;

	// Maps the engine's RenderFormat enum.
	protected override void MapFormat( TextureResource t )
	{
		int f = t.PixelFormat;
		t.Format = f switch
		{
			6 => TexFormat.R8,
			11 => TexFormat.RG8,
			18 or 20 => TexFormat.RGBA8,
			23 or 24 => TexFormat.BGRA8,
			40 => TexFormat.RGBA16F,
			45 => TexFormat.R32F,
			51 => TexFormat.RGBA32F,
			54 or 55 or 56 or 57 => TexFormat.BC1,
			58 or 59 => TexFormat.BC2,
			60 or 61 => TexFormat.BC3,
			62 => TexFormat.BC4,
			63 => TexFormat.BC5,
			64 or 65 => TexFormat.BC6H,
			66 or 67 => TexFormat.BC7,
			_ => TexFormat.Unknown,
		};
		t.IsSrgb = f is 20 or 24 or 55 or 57 or 59 or 61 or 67;
	}
}
