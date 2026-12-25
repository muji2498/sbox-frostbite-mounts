using System;
using System.Buffers.Binary;
using System.Linq;

namespace Frostbite.Resources;

/// <summary>
/// Decodes BC6H, the blocks of high dynamic range colours, in its unsigned form.
/// </summary>
public static class Bc6h
{
	public const int BlockSize = 16;

	// Where each mode's bits go, in the order they're stored: a channel, which of the endpoints it's of, then how many of its
	// low bits come next (:) or the one bit that does (@). The first ten modes have two pairs of endpoints and the rest one.
	static readonly (int Value, int Shift, int Count)[][] Modes = new[]
	{
		"g2@4 b2@4 b3@4 r0:10 g0:10 b0:10 r1:5 g3@4 g2:4 g1:5 b3@0 g3:4 b1:5 b3@1 b2:4 r2:5 b3@2 r3:5 b3@3",
		"g2@5 g3@4 g3@5 r0:7 b3@0 b3@1 b2@4 g0:7 b2@5 b3@2 g2@4 b0:7 b3@3 b3@5 b3@4 r1:6 g2:4 g1:6 g3:4 b1:6 b2:4 r2:6 r3:6",
		"r0:10 g0:10 b0:10 r1:5 r0@10 g2:4 g1:4 g0@10 b3@0 g3:4 b1:4 b0@10 b3@1 b2:4 r2:5 b3@2 r3:5 b3@3",
		"r0:10 g0:10 b0:10 r1:4 r0@10 g3@4 g2:4 g1:5 g0@10 g3:4 b1:4 b0@10 b3@1 b2:4 r2:4 b3@0 b3@2 r3:4 g2@4 b3@3",
		"r0:10 g0:10 b0:10 r1:4 r0@10 b2@4 g2:4 g1:4 g0@10 b3@0 g3:4 b1:5 b0@10 b2:4 r2:4 b3@1 b3@2 r3:4 b3@4 b3@3",
		"r0:9 b2@4 g0:9 g2@4 b0:9 b3@4 r1:5 g3@4 g2:4 g1:5 b3@0 g3:4 b1:5 b3@1 b2:4 r2:5 b3@2 r3:5 b3@3",
		"r0:8 g3@4 b2@4 g0:8 b3@2 g2@4 b0:8 b3@3 b3@4 r1:6 g2:4 g1:5 b3@0 g3:4 b1:5 b3@1 b2:4 r2:6 r3:6",
		"r0:8 b3@0 b2@4 g0:8 g2@5 g2@4 b0:8 g3@5 b3@4 r1:5 g3@4 g2:4 g1:6 g3:4 b1:5 b3@1 b2:4 r2:5 b3@2 r3:5 b3@3",
		"r0:8 b3@1 b2@4 g0:8 b2@5 g2@4 b0:8 b3@5 b3@4 r1:5 g3@4 g2:4 g1:5 b3@0 g3:4 b1:6 b2:4 r2:5 b3@2 r3:5 b3@3",
		"r0:6 g3@4 b3@0 b3@1 b2@4 g0:6 g2@5 b2@5 b3@2 g2@4 b0:6 g3@5 b3@3 b3@5 b3@4 r1:6 g2:4 g1:6 g3:4 b1:6 b2:4 r2:6 r3:6",
		"r0:10 g0:10 b0:10 r1:10 g1:10 b1:10",
		"r0:10 g0:10 b0:10 r1:9 r0@10 g1:9 g0@10 b1:9 b0@10",
		"r0:10 g0:10 b0:10 r1:8 r0@11 r0@10 g1:8 g0@11 g0@10 b1:8 b0@11 b0@10",
		"r0:10 g0:10 b0:10 r1:4 r0@15 r0@14 r0@13 r0@12 r0@11 r0@10 g1:4 g0@15 g0@14 g0@13 g0@12 g0@11 g0@10 b1:4 b0@15 b0@14 b0@13 b0@12 b0@11 b0@10",
	}.Select( mode => mode.Split( ' ' ).Select( Field ).ToArray() ).ToArray();

	// The two modes whose endpoints are all stored whole; the others' are how far they are from the first.
	const int OnePair = 10, WholeOfTwo = 9, WholeOfOne = 10;

	// How many bits each mode has of each value.
	static readonly int[][] Widths = Modes.Select( mode => Enumerable.Range( 0, 12 ).Select( v => mode.Where( f => f.Value == v ).Sum( f => f.Count ) ).ToArray() ).ToArray();

	// The texels of the second pair in each way of sharing a block out, a bit each, and the one of them stored a bit short.
	static readonly ushort[] Second =
	{
		0xCCCC, 0x8888, 0xEEEE, 0xECC8, 0xC880, 0xFEEC, 0xFEC8, 0xEC80, 0xC800, 0xFFEC, 0xFE80, 0xE800, 0xFFE8, 0xFF00, 0xFFF0, 0xF000,
		0xF710, 0x008E, 0x7100, 0x08CE, 0x008C, 0x7310, 0x3100, 0x8CCE, 0x088C, 0x3110, 0x6666, 0x366C, 0x17E8, 0x0FF0, 0x718E, 0x399C,
	};
	static readonly byte[] Short = { 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 2, 8, 2, 2, 8, 8, 15, 2, 8, 2, 2, 8, 8, 2, 2 };

	static readonly byte[] Weights3 = { 0, 9, 18, 27, 37, 46, 55, 64 };
	static readonly byte[] Weights4 = { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 };

	static (int Value, int Shift, int Count) Field( string text )
	{
		int value = (text[1] - '0') * 3 + "rgb".IndexOf( text[0] ), number = int.Parse( text[3..] );
		return text[2] == ':' ? (value, 0, number) : (value, number, 1);
	}

	/// <summary>A block's sixteen texels, row by row, three values each.</summary>
	public static void Decode( ReadOnlySpan<byte> block, Span<float> rgb )
	{
		var bits = new UInt128( BinaryPrimitives.ReadUInt64LittleEndian( block[8..] ), BinaryPrimitives.ReadUInt64LittleEndian( block ) );
		int Take( int count )
		{
			int v = (int)(uint)bits & ((1 << count) - 1);
			bits >>= count;
			return v;
		}

		int mode = Take( 2 );
		if ( mode > 1 )
		{
			// Two bits then three: 2 and 3 in the first are the modes with two pairs and with one.
			int rest = Take( 3 );
			mode = mode == 2 ? 2 + rest : OnePair + rest;
			if ( mode >= Modes.Length ) { rgb[..48].Clear(); return; }
		}

		Span<int> ends = stackalloc int[12];
		ends.Clear();
		foreach ( var (value, shift, count) in Modes[mode] ) ends[value] |= Take( count ) << shift;
		bool one = mode >= OnePair;
		int split = one ? 0 : Take( 5 );
		int points = one ? 2 : 4;
		var widths = Widths[mode];
		for ( int v = 0; v < points * 3; v++ )
		{
			int width = widths[v % 3];
			if ( v >= 3 && mode is not (WholeOfTwo or WholeOfOne) )
			{
				int unused = 32 - widths[v];
				ends[v] = (ends[v % 3] + (ends[v] << unused >> unused)) & ((1 << width) - 1);
			}
		}
		for ( int v = 0; v < points * 3; v++ )
		{
			int width = widths[v % 3], x = ends[v];
			if ( width < 15 && x != 0 ) ends[v] = x == (1 << width) - 1 ? 0xFFFF : ((x << 16) + 0x8000) >> width;
		}

		var weights = one ? Weights4 : Weights3;
		for ( int i = 0; i < 16; i++ )
		{
			int pair = one ? 0 : Second[split] >> i & 1;
			bool isShort = i == 0 || !one && i == Short[split];
			int weight = weights[Take( (one ? 4 : 3) - (isShort ? 1 : 0) )];
			for ( int c = 0; c < 3; c++ )
			{
				int from = ends[pair * 6 + c], to = ends[pair * 6 + 3 + c];
				int mixed = (from * (64 - weight) + to * weight + 32) >> 6;
				rgb[i * 3 + c] = (float)BitConverter.UInt16BitsToHalf( (ushort)(mixed * 31 >> 6) );
			}
		}
	}
}
