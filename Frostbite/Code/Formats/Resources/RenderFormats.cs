namespace Frostbite.Resources;

/// <summary>
/// The engine's RenderFormat enum, which textures name their pixels' format by from 2014 on.
/// </summary>
public static class RenderFormats
{
	public static void Map( TextureResource t )
	{
		int f = t.PixelFormat;
		t.Format = f switch
		{
			6 => TexFormat.R8,
			11 => TexFormat.RG8,
			18 or 20 => TexFormat.RGBA8,
			23 or 24 => TexFormat.BGRA8,
			29 => TexFormat.RGB9E5,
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
