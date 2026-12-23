using System;

namespace Frostbite.Video;

/// <summary>
/// VP6's inverse cosine transform: fixed point, so every decoder rounds alike.
/// </summary>
static class Vp6Transform
{
	// Cosines of multiples of a sixteenth of a half turn, in 65536ths.
	const int C1 = 64277, C2 = 60547, C3 = 54491, C4 = 46341, C5 = 36410, C6 = 25080, C7 = 12785;

	static int Times( int cosine, int value ) => (int)((long)cosine * value >> 16);

	/// <summary>
	/// Adds a block's transform to 8 by 8 pixels, or to mid grey when it's predicted from nothing.
	/// </summary>
	public static void Add( int[] block, byte[] to, int at, int width, bool fromGrey )
	{
		for ( int i = 0; i < 64; i += 8 ) Pass( block, i, 1, 0 );
		for ( int i = 0; i < 8; i++ ) Pass( block, i, 8, 8 );
		for ( int y = 0; y < 8; y++, at += width )
			for ( int x = 0; x < 8; x++ )
				to[at + x] = (byte)Math.Clamp( (fromGrey ? 128 : to[at + x]) + (block[y * 8 + x] >> 4), 0, 255 );
	}

	static void Pass( int[] v, int at, int step, int round )
	{
		int v0 = v[at], v1 = v[at + step], v2 = v[at + 2 * step], v3 = v[at + 3 * step];
		int v4 = v[at + 4 * step], v5 = v[at + 5 * step], v6 = v[at + 6 * step], v7 = v[at + 7 * step];
		int a = Times( C1, v1 ) + Times( C7, v7 ), b = Times( C7, v1 ) - Times( C1, v7 );
		int c = Times( C3, v3 ) + Times( C5, v5 ), d = Times( C3, v5 ) - Times( C5, v3 );
		int ad = Times( C4, a - c ), bd = Times( C4, b - d ), cd = a + c, dd = b + d;
		int e = Times( C4, v0 + v4 ) + round, f = Times( C4, v0 - v4 ) + round;
		int g = Times( C2, v2 ) + Times( C6, v6 ), h = Times( C6, v2 ) - Times( C2, v6 );
		int ed = e - g, gd = e + g, add = f + ad, bdd = bd - h, fd = f - ad, hd = bd + h;
		v[at] = gd + cd;
		v[at + 7 * step] = gd - cd;
		v[at + step] = add + hd;
		v[at + 2 * step] = add - hd;
		v[at + 3 * step] = ed + dd;
		v[at + 4 * step] = ed - dd;
		v[at + 5 * step] = fd + bdd;
		v[at + 6 * step] = fd - bdd;
	}
}
