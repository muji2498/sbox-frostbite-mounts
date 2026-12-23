using System;

namespace Frostbite.Compression;

/// <summary>
/// Managed LZ4 block decoder.
/// </summary>
public static class Lz4Decoder
{
	// Decodes an LZ4 block into dst, returning the bytes written.
	public static int Decompress( byte[] src, int srcOffset, int srcLength, byte[] dst, int dstOffset, int dstLength )
	{
		int ip = srcOffset;
		int ipEnd = srcOffset + srcLength;
		int op = dstOffset;
		int opEnd = dstOffset + dstLength;

		while ( ip < ipEnd )
		{
			int token = src[ip++];

			int literalLength = token >> 4;
			if ( literalLength == 15 )
			{
				int b;
				do { b = src[ip++]; literalLength += b; } while ( b == 255 && ip < ipEnd );
			}

			if ( literalLength > 0 )
			{
				if ( op + literalLength > opEnd || ip + literalLength > ipEnd )
					throw new InvalidOperationException( "LZ4 literal run out of range" );
				Buffer.BlockCopy( src, ip, dst, op, literalLength );
				ip += literalLength;
				op += literalLength;
			}

			// The last sequence has literals only.
			if ( ip >= ipEnd || op >= opEnd ) break;

			int offset = src[ip] | (src[ip + 1] << 8);
			ip += 2;
			if ( offset == 0 || op - offset < dstOffset ) throw new InvalidOperationException( "LZ4 match offset out of range" );

			int matchLength = token & 0xF;
			if ( matchLength == 15 )
			{
				int b;
				do { b = src[ip++]; matchLength += b; } while ( b == 255 && ip < ipEnd );
			}
			matchLength += 4;

			if ( op + matchLength > opEnd ) matchLength = opEnd - op;

			int from = op - offset;
			if ( offset >= matchLength )
			{
				Buffer.BlockCopy( dst, from, dst, op, matchLength );
				op += matchLength;
			}
			else
			{
				for ( int k = 0; k < matchLength; k++ ) dst[op++] = dst[from + k];
			}
		}

		return op - dstOffset;
	}
}
