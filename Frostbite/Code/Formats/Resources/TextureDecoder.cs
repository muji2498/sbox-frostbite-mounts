using System;

namespace Frostbite.Resources;

/// <summary>
/// Decodes one small mip of a texture, or of an array's first, on the CPU.
/// </summary>
public static class TextureDecoder
{
	// How wide a mip is read for what a texture is on average.
	const int DecodedSize = 64, EndpointsSize = 128;

	// The first mip no wider than size, as rgba rows with values as stored (no sRGB decode); null for formats it doesn't read.
	public static (int Width, int Height, float[] Rgba)? Decode( TextureResource header, byte[] data, int size = DecodedSize )
	{
		if ( data is null || header.Type is not (TextureType.TT_2d or TextureType.TT_2dArray) ) return null;
		int mips = Math.Max( 1, (int)header.MipCount );
		int offset = 0, mip = 0;
		for ( ; mip < mips - 1 && Math.Max( 1, header.Width >> mip ) > size; mip++ )
			offset += TextureResource.MipSize( header.Format, Math.Max( 1, header.Width >> mip ), Math.Max( 1, header.Height >> mip ) ) * header.Layers;
		int w = Math.Max( 1, header.Width >> mip ), h = Math.Max( 1, header.Height >> mip );
		if ( offset + TextureResource.MipSize( header.Format, w, h ) > data.Length ) return null;

		var rgba = new float[w * h * 4];
		int bw = (w + 3) / 4, bh = (h + 3) / 4;
		var block = new float[64];
		switch ( header.Format )
		{
			case TexFormat.BC1: case TexFormat.BC2: case TexFormat.BC3: case TexFormat.BC4: case TexFormat.BC5:
			{
				int bytes = header.Format is TexFormat.BC1 or TexFormat.BC4 ? 8 : 16;
				for ( int by = 0; by < bh; by++ )
					for ( int bx = 0; bx < bw; bx++ )
					{
						int at = offset + (by * bw + bx) * bytes;
						Array.Fill( block, 1f );
						switch ( header.Format )
						{
							case TexFormat.BC1: Colour( data, at, block, true ); break;
							case TexFormat.BC2: Colour( data, at + 8, block, false ); for ( int p = 0; p < 16; p++ ) block[p * 4 + 3] = ((data[at + p / 2] >> (p % 2 * 4)) & 15) / 15f; break;
							case TexFormat.BC3: Colour( data, at + 8, block, false ); Single( data, at, block, 3 ); break;
							case TexFormat.BC4: Single( data, at, block, 0 ); for ( int p = 0; p < 16; p++ ) block[p * 4 + 1] = block[p * 4 + 2] = block[p * 4]; break;
							case TexFormat.BC5: Single( data, at, block, 0 ); Single( data, at + 8, block, 1 ); for ( int p = 0; p < 16; p++ ) block[p * 4 + 2] = 0; break;
						}
						for ( int p = 0; p < 16; p++ )
						{
							int x = bx * 4 + p % 4, y = by * 4 + p / 4;
							if ( x < w && y < h ) Array.Copy( block, p * 4, rgba, (y * w + x) * 4, 4 );
						}
					}
				break;
			}
			case TexFormat.RGBA8: case TexFormat.BGRA8:
				for ( int i = 0; i < w * h; i++ )
					for ( int c = 0; c < 4; c++ ) rgba[i * 4 + c] = data[offset + i * 4 + (header.Format == TexFormat.BGRA8 && c < 3 ? 2 - c : c)] / 255f;
				break;
			case TexFormat.R8:
				for ( int i = 0; i < w * h; i++ ) { float v = data[offset + i] / 255f; rgba[i * 4] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = v; rgba[i * 4 + 3] = 1; }
				break;
			default: return null;
		}
		return (w, h, rgba);
	}

	/// <summary>The first mip <see cref="Stats"/> reads.</summary>
	public static int StatsMip( TextureResource header ) => MipNoWider( header, header.Format == TexFormat.BC7 ? EndpointsSize : DecodedSize );

	internal static int MipNoWider( TextureResource header, int size )
	{
		int mip = 0;
		while ( mip < header.MipCount - 1 && Math.Max( 1, header.Width >> mip ) > size ) mip++;
		return mip;
	}

	public static (float[] Mean, float[] Deviation)? Stats( TextureResource header, byte[] data )
	{
		if ( (header.Format == TexFormat.BC7 ? Endpoints( header, data ) : Decode( header, data )) is not { } image ) return null;
		var mean = new double[4]; var square = new double[4];
		int n = image.Width * image.Height;
		for ( int i = 0; i < n; i++ )
			for ( int c = 0; c < 4; c++ )
			{
				double v = image.Rgba[i * 4 + c];
				if ( header.IsSrgb && c < 3 ) v = SrgbToLinear( (float)v );
				mean[c] += v; square[c] += v * v;
			}
		var m = new float[4]; var d = new float[4];
		for ( int c = 0; c < 4; c++ ) { m[c] = (float)(mean[c] / n); d[c] = (float)Math.Sqrt( Math.Max( 0, square[c] / n - m[c] * (double)m[c] ) ); }
		return (m, d);
	}

	/// <summary>The mean colour, linear, of the largest mip's row some way (0 to 1) down it; null for formats it doesn't read.</summary>
	public static Vector3? RowMean( TextureResource header, byte[] data, float down )
	{
		if ( data is null || header.Format != TexFormat.BC6H || header.Type != TextureType.TT_2d ) return null;
		int row = Math.Clamp( (int)(down * header.Height), 0, header.Height - 1 );
		int across = (header.Width + 3) / 4, start = row / 4 * across * Bc6h.BlockSize;
		if ( start + across * Bc6h.BlockSize > data.Length ) return null;
		Span<float> block = stackalloc float[48];
		var sum = Vector3.Zero;
		for ( int x = 0; x < header.Width; x++ )
		{
			if ( x % 4 == 0 ) Bc6h.Decode( data.AsSpan( start + x / 4 * Bc6h.BlockSize, Bc6h.BlockSize ), block );
			int at = (row % 4 * 4 + x % 4) * 3;
			sum += new Vector3( block[at], block[at + 1], block[at + 2] );
		}
		return sum / header.Width;
	}

	// BC7: subsets, then the bits of the partition, rotation, index selection, colour, alpha, each endpoint's own low bit
	// and each subset's shared one, by mode.
	static readonly int[][] Bc7Modes =
	{
		new[] { 3, 4, 0, 0, 4, 0, 1, 0 }, new[] { 2, 6, 0, 0, 6, 0, 0, 1 }, new[] { 3, 6, 0, 0, 5, 0, 0, 0 }, new[] { 2, 6, 0, 0, 7, 0, 1, 0 },
		new[] { 1, 0, 2, 1, 5, 6, 0, 0 }, new[] { 1, 0, 2, 0, 7, 8, 0, 0 }, new[] { 1, 0, 0, 0, 7, 7, 1, 0 }, new[] { 2, 6, 0, 0, 5, 5, 1, 0 },
	};

	// A BC7 mip no wider than size as the endpoints its blocks' colours run between, a row of six a block: enough for
	// what a texture is on average, without which texel is where between them.
	internal static (int Width, int Height, float[] Rgba)? Endpoints( TextureResource header, byte[] data, int size = EndpointsSize )
	{
		const int Block = 16, Each = 6;
		if ( data is null || header.Type is not (TextureType.TT_2d or TextureType.TT_2dArray) ) return null;
		int mips = Math.Max( 1, (int)header.MipCount );
		int offset = 0, mip = 0;
		for ( ; mip < mips - 1 && Math.Max( 1, header.Width >> mip ) > size; mip++ )
			offset += TextureResource.MipSize( header.Format, Math.Max( 1, header.Width >> mip ), Math.Max( 1, header.Height >> mip ) ) * header.Layers;
		int blocks = TextureResource.MipSize( header.Format, Math.Max( 1, header.Width >> mip ), Math.Max( 1, header.Height >> mip ) ) / Block;
		if ( blocks == 0 || offset + blocks * Block > data.Length ) return null;
		var rgba = new float[blocks * Each * 4];
		var ends = new int[24];
		for ( int b = 0; b < blocks; b++ )
		{
			int at = offset + b * Block, bit = 0;
			int Bits( int count )
			{
				int v = 0;
				for ( int i = 0; i < count; i++, bit++ ) v |= ((data[at + (bit >> 3)] >> (bit & 7)) & 1) << i;
				return v;
			}
			int mode = 0;
			while ( mode < 8 && Bits( 1 ) == 0 ) mode++;
			if ( mode == 8 ) continue;
			var m = Bc7Modes[mode];
			int points = m[0] * 2;
			Bits( m[1] );
			int rotation = Bits( m[2] );
			Bits( m[3] );
			for ( int c = 0; c < 4; c++ ) for ( int e = 0; e < points; e++ ) ends[e * 4 + c] = Bits( c < 3 ? m[4] : m[5] );
			int shared = 0;
			for ( int e = 0; e < points; e++ )
			{
				bool low = m[6] + m[7] > 0;
				if ( m[6] > 0 || m[7] > 0 && e % 2 == 0 ) shared = Bits( 1 );
				for ( int c = 0; c < 4; c++ )
				{
					int width = c < 3 ? m[4] : m[5], v = ends[e * 4 + c];
					if ( width == 0 ) { ends[e * 4 + c] = 255; continue; }
					if ( low ) { v = v << 1 | shared; width++; }
					ends[e * 4 + c] = v << (8 - width) | v >> (2 * width - 8);
				}
				if ( rotation > 0 ) (ends[e * 4 + 3], ends[e * 4 + rotation - 1]) = (ends[e * 4 + rotation - 1], ends[e * 4 + 3]);
			}
			for ( int e = 0; e < Each; e++ ) for ( int c = 0; c < 4; c++ ) rgba[(b * Each + e) * 4 + c] = ends[e % points * 4 + c] / 255f;
		}
		return (Each, blocks, rgba);
	}

	public static float SrgbToLinear( float v ) => v <= 0.04045f ? v / 12.92f : MathF.Pow( (v + 0.055f) / 1.055f, 2.4f );

	/// <summary>One texel of a BC1 block, by its place in the block's rows.</summary>
	public static Vector3 Bc1Texel( byte[] data, int at, int texel )
	{
		var block = new float[64];
		Colour( data, at, block, true );
		return new Vector3( block[texel * 4], block[texel * 4 + 1], block[texel * 4 + 2] );
	}

	static void Colour( byte[] data, int at, float[] block, bool bc1 )
	{
		ushort c0 = (ushort)(data[at] | data[at + 1] << 8), c1 = (ushort)(data[at + 2] | data[at + 3] << 8);
		var palette = new float[16];
		Unpack( c0, palette, 0 ); Unpack( c1, palette, 4 );
		bool four = !bc1 || c0 > c1;
		for ( int c = 0; c < 3; c++ )
		{
			palette[8 + c] = four ? (2 * palette[c] + palette[4 + c]) / 3 : (palette[c] + palette[4 + c]) / 2;
			palette[12 + c] = four ? (palette[c] + 2 * palette[4 + c]) / 3 : 0;
		}
		palette[3] = palette[7] = palette[11] = 1;
		palette[15] = four ? 1 : 0;
		uint indices = (uint)(data[at + 4] | data[at + 5] << 8 | data[at + 6] << 16 | data[at + 7] << 24);
		for ( int p = 0; p < 16; p++ )
		{
			int i = (int)((indices >> (p * 2)) & 3);
			for ( int c = 0; c < 3; c++ ) block[p * 4 + c] = palette[i * 4 + c];
			if ( bc1 ) block[p * 4 + 3] = palette[i * 4 + 3];
		}
	}

	static void Unpack( ushort c, float[] palette, int at )
	{
		palette[at] = ((c >> 11) & 31) / 31f;
		palette[at + 1] = ((c >> 5) & 63) / 63f;
		palette[at + 2] = (c & 31) / 31f;
	}

	static void Single( byte[] data, int at, float[] block, int channel )
	{
		float a0 = data[at] / 255f, a1 = data[at + 1] / 255f;
		var values = new float[8];
		values[0] = a0; values[1] = a1;
		if ( data[at] > data[at + 1] ) for ( int i = 1; i < 7; i++ ) values[i + 1] = ((7 - i) * a0 + i * a1) / 7;
		else { for ( int i = 1; i < 5; i++ ) values[i + 1] = ((5 - i) * a0 + i * a1) / 5; values[6] = 0; values[7] = 1; }
		ulong bits = 0;
		for ( int i = 0; i < 6; i++ ) bits |= (ulong)data[at + 2 + i] << (8 * i);
		for ( int p = 0; p < 16; p++ ) block[p * 4 + channel] = values[(int)((bits >> (3 * p)) & 7)];
	}
}
