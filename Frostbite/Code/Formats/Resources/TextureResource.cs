using System;

namespace Frostbite.Resources;

public enum TextureType : uint
{
	TT_2d = 0,
	TT_Cube = 1,
	TT_3d = 2,
	TT_2dArray = 3,
	TT_1dArray = 4,
	TT_1d = 5,
}

public enum TexFormat
{
	Unknown,
	BC1, BC2, BC3, BC4, BC5, BC6H, BC7,
	RGBA8, BGRA8, R8, RG8, R16, RGBA16F, RGBA32F, R32F, RGB9E5,
}

/// <summary>
/// A texture resource header.
/// </summary>
public sealed class TextureResource
{
	public TextureType Type;
	public int PixelFormat;
	public TexFormat Format;
	public bool IsSrgb;
	// Two channel normal map stored in alpha and green (NormalDXT5) rather than red and green.
	public bool NormalInAlphaGreen;
	public ushort Flags;
	public ushort Width, Height, Depth, SliceCount;
	// An array's textures; its chunk holds each mip of all of them in turn.
	public int Layers => Type == TextureType.TT_2dArray ? Math.Max( 1, (int)SliceCount ) : 1;
	public byte MipCount, FirstMip;
	public Guid ChunkId;
	public uint[] MipSizes = new uint[15];
	public uint ChunkSize;
	public uint AssetNameHash;
	public string TextureGroup;

	public string FormatName => Format.ToString() + (IsSrgb ? "_SRGB" : "");

	public static int BlockSize( TexFormat f ) => f switch
	{
		TexFormat.BC1 or TexFormat.BC4 => 8,
		TexFormat.BC2 or TexFormat.BC3 or TexFormat.BC5 or TexFormat.BC6H or TexFormat.BC7 => 16,
		_ => 0
	};

	public static int BytesPerPixel( TexFormat f ) => f switch
	{
		TexFormat.R8 => 1,
		TexFormat.RG8 or TexFormat.R16 => 2,
		TexFormat.RGBA8 or TexFormat.BGRA8 or TexFormat.R32F or TexFormat.RGB9E5 => 4,
		TexFormat.RGBA16F => 8,
		TexFormat.RGBA32F => 16,
		_ => 0
	};

	/// <summary>The first mip no bigger than a square of a size: 0 where the whole texture is. A long strip, a line of text say, keeps its height.</summary>
	public int MipWithin( int size )
	{
		int mip = 0;
		while ( mip < MipCount - 1 && (long)(Width >> mip) * (Height >> mip) > (long)size * size ) mip++;
		return mip;
	}

	/// <summary>Where a mip starts in the texture's data, which has the largest first.</summary>
	public long OffsetOf( int mip )
	{
		long offset = 0;
		for ( int i = 0; i < mip; i++ ) offset += (long)MipSize( Format, Math.Max( 1, Width >> i ), Math.Max( 1, Height >> i ) ) * Layers;
		return offset;
	}

	/// <summary>The texture as it'd be if a mip of it were its largest.</summary>
	public TextureResource From( int mip ) => new()
	{
		Type = Type,
		PixelFormat = PixelFormat,
		Format = Format,
		IsSrgb = IsSrgb,
		NormalInAlphaGreen = NormalInAlphaGreen,
		Flags = Flags,
		Width = (ushort)Math.Max( 1, Width >> mip ),
		Height = (ushort)Math.Max( 1, Height >> mip ),
		Depth = Depth,
		SliceCount = SliceCount,
		MipCount = (byte)(MipCount - mip),
		FirstMip = FirstMip,
		ChunkId = ChunkId,
		MipSizes = MipSizes[Math.Min( mip, MipSizes.Length )..],
		ChunkSize = ChunkSize,
		AssetNameHash = AssetNameHash,
		TextureGroup = TextureGroup,
	};

	public static int MipSize( TexFormat format, int width, int height )
	{
		int bs = BlockSize( format );
		if ( bs > 0 ) return Math.Max( 1, (width + 3) / 4 ) * Math.Max( 1, (height + 3) / 4 ) * bs;
		return width * height * BytesPerPixel( format );
	}
}
