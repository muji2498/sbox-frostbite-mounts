using System;

namespace Frostbite.Video;

// Blocks predicted from another frame, moved by their vectors.
public sealed partial class Vp6Decoder
{
	// A block and the row and column after it, which it's blended with.
	const int Window = 9;

	readonly byte[] _window = new byte[Window * Window];
	readonly int[] _across = new int[8 * Window];

	// Vectors are in quarters of a pixel, eighths of one for colour.
	void Predict( int block, byte[] from, byte[] to, int width, int height, int x, int y )
	{
		var vector = _vectors[block];
		int at = y * width + x;
		if ( vector.IsZero )
		{
			for ( int i = 0; i < 8; i++, at += width ) Array.Copy( from, at, to, at, 8 );
			return;
		}

		int shift = block < 4 ? 2 : 3, eighths = 3 - shift, part = (1 << shift) - 1;
		int left = x + (vector.X >> shift), top = y + (vector.Y >> shift);
		for ( int i = 0; i < Window; i++ )
		{
			int line = Math.Clamp( top + i, 0, height - 1 ) * width;
			if ( left >= 0 && left + Window <= width ) Array.Copy( from, line + left, _window, i * Window, Window );
			else for ( int k = 0; k < Window; k++ ) _window[i * Window + k] = from[line + Math.Clamp( left + k, 0, width - 1 )];
		}

		int right = (vector.X & part) << eighths, down = (vector.Y & part) << eighths;
		for ( int i = 0; i < Window; i++ )
			for ( int k = 0; k < 8; k++ )
				_across[i * 8 + k] = (8 - right) * _window[i * Window + k] + right * _window[i * Window + k + 1] + 4 >> 3;
		for ( int i = 0; i < 8; i++, at += width )
			for ( int k = 0; k < 8; k++ )
				to[at + k] = (byte)((8 - down) * _across[i * 8 + k] + down * _across[i * 8 + 8 + k] + 4 >> 3);
	}
}
