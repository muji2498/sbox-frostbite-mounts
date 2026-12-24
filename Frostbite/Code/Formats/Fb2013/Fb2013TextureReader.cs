using Frostbite.Resources;

namespace Frostbite.Fb2013;

/// <summary>
/// The early Frostbite 3 texture header.
/// </summary>
public sealed class Fb2013TextureReader : TextureReader
{
	public override uint ResType => 0x5C4954A6;

	protected override void MapFormat( TextureResource t )
	{
		int f = t.PixelFormat;
		t.Format = f switch
		{
			0 or 1 or 20 => TexFormat.BC1,          // DXT1, DXT1A, NormalDXT1
			2 => TexFormat.BC2,                    // DXT3
			3 or 21 or 22 => TexFormat.BC3,         // DXT5, NormalDXT5, NormalDXT5RGA
			4 => TexFormat.BC4,                    // DXT5A
			5 or 19 => TexFormat.BC5,               // DXN, NormalDXN
			6 => TexFormat.BC7,
			// ARGB8888 names the packed word: the bytes are red, green, blue, alpha.
			11 => TexFormat.RGBA8,
			12 => TexFormat.R8,                    // L8
			13 => TexFormat.R16,                   // L16
			15 => TexFormat.RGBA16F,               // ABGR16F
			16 => TexFormat.RGBA32F,               // ABGR32F
			18 => TexFormat.R32F,
			23 => TexFormat.RG8,
			42 => TexFormat.RGB9E5,                // R9G9B9E5F
			_ => TexFormat.Unknown,
		};
		t.NormalInAlphaGreen = f == 21;
		// TextureFlags 2: sampled as sRGB.
		t.IsSrgb = (t.Flags & 2) != 0;
	}
}
