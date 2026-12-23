using System;
using System.Buffers.Binary;

namespace Frostbite.IO;

/// <summary>
/// CityHash64, as of version 1.1.
/// </summary>
public static class CityHash
{
	const ulong K0 = 0xc3a5c85c97cb3127, K1 = 0xb492b66fbe98f273, K2 = 0x9ae16a3b2f90404f, Multiplier = 0x9ddfea08eb382d69;

	public static ulong Hash64( ReadOnlySpan<byte> s )
	{
		int n = s.Length;
		if ( n <= 16 ) return Short( s );
		ulong mul = K2 + (ulong)n * 2;
		if ( n <= 32 )
		{
			ulong a = U64( s, 0 ) * K1, b = U64( s, 8 ), c = U64( s, n - 8 ) * mul, d = U64( s, n - 16 ) * K2;
			return Hash128( Rotate( a + b, 43 ) + Rotate( c, 30 ) + d, a + Rotate( b + K2, 18 ) + c, mul );
		}
		if ( n <= 64 )
		{
			ulong a = U64( s, 0 ) * K2, b = U64( s, 8 ), c = U64( s, n - 24 ), d = U64( s, n - 32 );
			ulong e = U64( s, 16 ) * K2, f = U64( s, 24 ) * 9, g = U64( s, n - 8 ), h = U64( s, n - 16 ) * mul;
			ulong u = Rotate( a + g, 43 ) + (Rotate( b, 30 ) + c) * 9;
			ulong v = ((a + g) ^ d) + f + 1;
			ulong w = BinaryPrimitives.ReverseEndianness( (u + v) * mul ) + h;
			ulong x = Rotate( e + f, 42 ) + c;
			ulong y = (BinaryPrimitives.ReverseEndianness( (v + w) * mul ) + g) * mul;
			ulong z = e + f + c;
			a = BinaryPrimitives.ReverseEndianness( (x + z) * mul + y ) + b;
			return Mix( (z + a) * mul + d + h ) * mul + x;
		}
		return Long( s );
	}

	public static ulong Hash64( ReadOnlySpan<byte> s, ulong seed ) => Hash128( Hash64( s ) - K2, seed, Multiplier );

	static ulong Short( ReadOnlySpan<byte> s )
	{
		int n = s.Length;
		ulong mul = K2 + (ulong)n * 2;
		if ( n >= 8 )
		{
			ulong a = U64( s, 0 ) + K2, b = U64( s, n - 8 );
			return Hash128( Rotate( b, 37 ) * mul + a, (Rotate( a, 25 ) + b) * mul, mul );
		}
		if ( n >= 4 ) return Hash128( (ulong)n + ((ulong)U32( s, 0 ) << 3), U32( s, n - 4 ), mul );
		if ( n == 0 ) return K2;
		uint y = s[0] + ((uint)s[n >> 1] << 8), z = (uint)n + ((uint)s[n - 1] << 2);
		return Mix( y * K2 ^ z * K0 ) * K2;
	}

	static ulong Long( ReadOnlySpan<byte> s )
	{
		int n = s.Length;
		ulong x = U64( s, n - 40 ), y = U64( s, n - 16 ) + U64( s, n - 56 );
		ulong z = Hash128( U64( s, n - 48 ) + (ulong)n, U64( s, n - 24 ), Multiplier );
		var v = Weak( s, n - 64, (ulong)n, z );
		var w = Weak( s, n - 32, y + K1, x );
		x = x * K1 + U64( s, 0 );
		for ( int i = 0, left = (n - 1) & ~63; left != 0; i += 64, left -= 64 )
		{
			x = Rotate( x + y + v.A + U64( s, i + 8 ), 37 ) * K1;
			y = Rotate( y + v.B + U64( s, i + 48 ), 42 ) * K1;
			x ^= w.B;
			y += v.A + U64( s, i + 40 );
			z = Rotate( z + w.A, 33 ) * K1;
			v = Weak( s, i, v.B * K1, x + w.A );
			w = Weak( s, i + 32, z + w.B, y + U64( s, i + 16 ) );
			(z, x) = (x, z);
		}
		return Hash128( Hash128( v.A, w.A, Multiplier ) + Mix( y ) * K1 + z, Hash128( v.B, w.B, Multiplier ) + x, Multiplier );
	}

	static (ulong A, ulong B) Weak( ReadOnlySpan<byte> s, int i, ulong a, ulong b )
	{
		ulong z = U64( s, i + 24 );
		a += U64( s, i );
		b = Rotate( b + a + z, 21 );
		ulong c = a;
		a += U64( s, i + 8 ) + U64( s, i + 16 );
		b += Rotate( a, 44 );
		return (a + z, b + c);
	}

	static ulong Hash128( ulong u, ulong v, ulong mul )
	{
		ulong a = Mix( (u ^ v) * mul );
		return Mix( (v ^ a) * mul ) * mul;
	}

	static ulong Mix( ulong v ) => v ^ (v >> 47);
	static ulong Rotate( ulong v, int by ) => (v >> by) | (v << (64 - by));
	static ulong U64( ReadOnlySpan<byte> s, int at ) => BinaryPrimitives.ReadUInt64LittleEndian( s[at..] );
	static uint U32( ReadOnlySpan<byte> s, int at ) => BinaryPrimitives.ReadUInt32LittleEndian( s[at..] );
}
