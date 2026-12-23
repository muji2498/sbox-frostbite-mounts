using System;

namespace Frostbite.Video;

// Frames whose coefficients are Huffman coded, quicker to read than arithmetic ones. The codes are made from the same models.
public sealed partial class Vp6Decoder
{
	// What each model splits, as pairs of nodes: leaves first, then the splits in order from the top.
	static readonly byte[] CoefficientSplits = { 13, 14, 11, 0, 1, 15, 16, 18, 2, 17, 3, 4, 19, 20, 5, 6, 21, 22, 7, 8, 9, 10 };
	static readonly byte[] RunSplits = { 10, 13, 11, 12, 0, 1, 2, 3, 14, 8, 15, 16, 4, 5, 6, 7 };

	// Coefficients by size: none, 1 to 4, ranges of larger ones, and the block's end.
	const int Sizes = 12, NoneSize = 0, EndSize = 11;
	const int RunLengths = 9, HuffmanGroups = 4;

	readonly HuffmanCode[] _dcCodes = new HuffmanCode[2], _runCodes = new HuffmanCode[2], _acCodes = new HuffmanCode[3 * 2 * HuffmanGroups];
	// Blocks still to come without a DC coefficient, and without any after it, by luma and colour.
	readonly int[,] _without = new int[2, 2];

	void MakeCodes()
	{
		Array.Clear( _without );
		for ( int i = 0; i < 2; i++ )
		{
			_dcCodes[i] = new( _dc.AsSpan( i * 11, 11 ), CoefficientSplits, Sizes );
			_runCodes[i] = new( _runs.AsSpan( i * 14, RunLengths - 1 ), RunSplits, RunLengths );
		}
		for ( int i = 0; i < 6; i++ )
			for ( int group = 0; group < HuffmanGroups; group++ )
				_acCodes[i * HuffmanGroups + group] = new( _ac.AsSpan( (i * 6 + group) * 11, 11 ), CoefficientSplits, Sizes );
	}

	// A block's coefficients into _block.
	void ReadBlock( BitReader bits, int plane )
	{
		Array.Clear( _block );
		int step = Vp6Tables.AcStep[_quantizer] << 2, color = plane == 0 ? 0 : 1;
		var code = _dcCodes[color];
		int at = 0;
		while ( true )
		{
			int run = 1, kind = 0;
			if ( at < 2 && _without[at, color] > 0 )
			{
				_without[at, color]--;
				if ( at > 0 ) break;
			}
			else
			{
				int size = code.Read( bits );
				if ( size == EndSize )
				{
					if ( at == 1 ) _without[1, color] = ReadBlocksWithout( bits );
					break;
				}
				if ( size == NoneSize )
				{
					if ( at == 0 ) _without[0, color] = ReadBlocksWithout( bits );
					else
					{
						run += _runCodes[at >= 6 ? 1 : 0].Read( bits );
						if ( run >= RunLengths ) run += bits.Read( 6 );
					}
				}
				else
				{
					int value = Vp6Tables.LargeBias[size];
					if ( size > 4 ) value += bits.Read( size < 10 ? size - 4 : 11 );
					kind = value > 1 ? 2 : 1;
					if ( bits.Read( 1 ) != 0 ) value = -value;
					_block[Vp6Tables.ZigZag[_scan[at]]] = at == 0 ? value : value * step;
				}
			}
			at += run;
			if ( at >= 64 ) break;
			code = _acCodes[(kind * 2 + color) * HuffmanGroups + Math.Min( (int)Vp6Tables.Groups[at], HuffmanGroups - 1 )];
		}
	}

	static int ReadBlocksWithout( BitReader bits )
	{
		int count = bits.Read( 2 );
		if ( count == 2 ) return 2 + bits.Read( 2 );
		if ( count < 3 ) return count;
		return bits.Read( 1 ) == 0 ? 6 + bits.Read( 2 ) : 10 + bits.Read( 6 );
	}

	// Bits from the top of each byte down, zeros past the end.
	sealed class BitReader( byte[] data, int at, int end )
	{
		int _at = at * 8;
		readonly int _end = end * 8;

		public int Read( int count )
		{
			int value = 0;
			for ( ; count > 0; count--, _at++ ) value = value << 1 | (_at < _end ? data[_at >> 3] >> (7 - (_at & 7)) & 1 : 0);
			return value;
		}
	}

	/// <summary>A Huffman code for what a set of models splits.</summary>
	sealed class HuffmanCode
	{
		// Leaves and branches, lightest first. A branch's pair starts at Pair.
		readonly (int Count, int Symbol, int Pair)[] _nodes;
		const int Branch = -1;

		public HuffmanCode( ReadOnlySpan<byte> models, byte[] splits, int symbols )
		{
			Span<int> counts = stackalloc int[symbols * 2];
			counts[symbols] = 256;
			for ( int i = 0; i < symbols - 1; i++ )
			{
				int count = counts[symbols + i];
				counts[splits[i * 2]] = Math.Max( 1, count * models[i] >> 8 );
				counts[splits[i * 2 + 1]] = Math.Max( 1, count * (255 - models[i]) >> 8 );
			}

			_nodes = new (int, int, int)[symbols * 2];
			for ( int i = 0; i < symbols; i++ ) _nodes[i] = (counts[i], i, 0);
			// Where counts are level the later symbol goes first, and a branch before both.
			Array.Sort( _nodes, 0, symbols, Lightest );
			int filled = symbols;
			for ( int i = 0; i < symbols * 2 - 2; i += 2 )
			{
				int count = _nodes[i].Count + _nodes[i + 1].Count, at = filled++;
				for ( ; at > i + 2 && count <= _nodes[at - 1].Count; at-- ) _nodes[at] = _nodes[at - 1];
				_nodes[at] = (count, Branch, i);
			}
		}

		static readonly System.Collections.Generic.Comparer<(int Count, int Symbol, int Pair)> Lightest =
			System.Collections.Generic.Comparer<(int Count, int Symbol, int Pair)>.Create( ( a, b ) => a.Count != b.Count ? a.Count - b.Count : b.Symbol - a.Symbol );

		public int Read( BitReader bits )
		{
			int at = _nodes.Length - 2;
			while ( _nodes[at].Symbol == Branch ) at = _nodes[at].Pair + bits.Read( 1 );
			return _nodes[at].Symbol;
		}
	}
}
