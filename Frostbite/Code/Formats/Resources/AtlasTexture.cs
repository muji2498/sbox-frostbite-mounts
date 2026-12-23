using System;

namespace Frostbite.Resources;

/// <summary>
/// A particle atlas texture.
/// </summary>
public sealed class AtlasTexture
{
	public const uint ResType = 0x957C32B1;

	public int Width { get; private init; }
	public int Height { get; private init; }
	public Guid ChunkId { get; private init; }

	public static AtlasTexture Read( byte[] data )
	{
		if ( data is null || data.Length < 32 ) return null;
		return new AtlasTexture
		{
			Width = BitConverter.ToUInt16( data, 2 ),
			Height = BitConverter.ToUInt16( data, 4 ),
			ChunkId = new Guid( data.AsSpan( 16, 16 ) ),
		};
	}

	// "_8x4" is eight frames, four across, unless that makes the frames far from square.
	public (int Across, int Down) Layout( string name )
	{
		var file = name[(name.LastIndexOf( '/' ) + 1)..];
		foreach ( var part in file.Split( '_' ) )
		{
			int x = part.IndexOf( 'x' );
			if ( x <= 0 || x >= part.Length - 1 || !int.TryParse( part[..x], out int a ) || !int.TryParse( part[(x + 1)..], out int b )
				|| a is < 1 or > 64 || b is < 1 or > 16 ) continue;
			float Squareness( int across, int down ) => MathF.Abs( MathF.Log( (Width / (float)across) / (Height / (float)down) ) );
			if ( a % b == 0 && Squareness( b, a / b ) <= Squareness( a, b ) + 0.01f ) return (b, a / b);
			return (a, b);
		}
		return (1, 1);
	}

	// With halves 2 the frames fill the sheet's left half, the right half holding them again lit another way.
	public byte[] Frame( byte[] chunk, int across, int down, int frame, int maxFrameSize, out int frameWidth, out int frameHeight, int halves = 1 )
	{
		frameWidth = frameHeight = 0;
		if ( Decode( chunk, across, down, maxFrameSize, halves ) is not { } sheet ) return null;
		(frameWidth, frameHeight) = (sheet.FrameWidth, sheet.FrameHeight);
		return sheet.Cut( frame );
	}

	// The mip whose frames are no wider than maxFrameSize, decoded, to cut frames from.
	public Sheet Decode( byte[] chunk, int across, int down, int maxFrameSize, int halves = 1 )
	{
		int w = Width, h = Height;
		long offset = 0;
		while ( w / halves / across > maxFrameSize && w > 4 && h > 4 )
		{
			offset += Size( w, h );
			w = Math.Max( 1, w / 2 );
			h = Math.Max( 1, h / 2 );
		}
		if ( offset + Size( w, h ) > chunk.Length ) return null;
		return new Sheet( Bc3( chunk.AsSpan( (int)offset, Size( w, h ) ), w, h ), w, across, down, Math.Max( 1, w / halves / across ), Math.Max( 1, h / down ) );
	}

	public sealed record Sheet( byte[] Rgba, int Width, int Across, int Down, int FrameWidth, int FrameHeight )
	{
		public byte[] Cut( int frame )
		{
			frame = Math.Clamp( frame, 0, Across * Down - 1 );
			int x0 = frame % Across * FrameWidth, y0 = frame / Across * FrameHeight;
			var result = new byte[FrameWidth * FrameHeight * 4];
			for ( int y = 0; y < FrameHeight; y++ )
				Buffer.BlockCopy( Rgba, ((y0 + y) * Width + x0) * 4, result, y * FrameWidth * 4, FrameWidth * 4 );
			return result;
		}
	}

	static int Size( int w, int h ) => Math.Max( 1, (w + 3) / 4 ) * Math.Max( 1, (h + 3) / 4 ) * 16;

	// Per 4 x 4 block, 8 bytes of interpolated alpha then a BC1 colour block.
	static byte[] Bc3( ReadOnlySpan<byte> data, int w, int h )
	{
		var rgba = new byte[w * h * 4];
		int bw = Math.Max( 1, (w + 3) / 4 ), bh = Math.Max( 1, (h + 3) / 4 );
		Span<byte> alpha = stackalloc byte[8];
		Span<int> colors = stackalloc int[12];
		for ( int by = 0; by < bh; by++ )
			for ( int bx = 0; bx < bw; bx++ )
			{
				var block = data.Slice( (by * bw + bx) * 16, 16 );
				byte a0 = block[0], a1 = block[1];
				alpha[0] = a0; alpha[1] = a1;
				for ( int i = 1; i < 7; i++ )
					alpha[i + 1] = a0 > a1 ? (byte)(((7 - i) * a0 + i * a1) / 7) : i < 5 ? (byte)(((5 - i) * a0 + i * a1) / 5) : (byte)(i == 5 ? 0 : 255);
				ulong alphaBits = 0;
				for ( int i = 0; i < 6; i++ ) alphaBits |= (ulong)block[2 + i] << (8 * i);

				int c0 = block[8] | block[9] << 8, c1 = block[10] | block[11] << 8;
				Rgb( c0, colors, 0 );
				Rgb( c1, colors, 3 );
				for ( int c = 0; c < 3; c++ )
				{
					colors[6 + c] = (2 * colors[c] + colors[3 + c]) / 3;
					colors[9 + c] = (colors[c] + 2 * colors[3 + c]) / 3;
				}
				uint colorBits = (uint)(block[12] | block[13] << 8 | block[14] << 16 | block[15] << 24);

				for ( int py = 0; py < 4; py++ )
					for ( int px = 0; px < 4; px++ )
					{
						int x = bx * 4 + px, y = by * 4 + py;
						if ( x >= w || y >= h ) continue;
						int i = py * 4 + px;
						int ci = (int)(colorBits >> (2 * i) & 3);
						int ai = (int)(alphaBits >> (3 * i) & 7);
						int o = (y * w + x) * 4;
						rgba[o] = (byte)colors[ci * 3];
						rgba[o + 1] = (byte)colors[ci * 3 + 1];
						rgba[o + 2] = (byte)colors[ci * 3 + 2];
						rgba[o + 3] = alpha[ai];
					}
			}
		return rgba;
	}

	static void Rgb( int c, Span<int> into, int at )
	{
		into[at] = (c >> 11 & 31) * 255 / 31;
		into[at + 1] = (c >> 5 & 63) * 255 / 63;
		into[at + 2] = (c & 31) * 255 / 31;
	}
}
