using System;
using System.Buffers.Binary;
using System.Numerics;

namespace Frostbite.Compression;

/// <summary>
/// Fully managed Zstandard (RFC 8878) frame decoder.
/// </summary>
public sealed class ZstdDecoder
{
	const uint Magic = 0xFD2FB528;
	byte[] _out;
	int _outPos;
	int _outStart;
	readonly int[] _rep = new int[3];
	HuffmanTable _huf;
	FseTable _llTable, _ofTable, _mlTable;

	byte[] _literals = new byte[1 << 17];
	int _literalsLen;

	// Decodes a zstd frame into dst, returning the bytes written.
	public int Decompress( byte[] src, int srcOffset, int srcLength, byte[] dst, int dstOffset )
	{
		int ip = srcOffset;
		int end = srcOffset + srcLength;
		_out = dst;
		_outPos = dstOffset;

		while ( ip + 4 <= end )
		{
			uint magic = ReadU32( src, ip );
			if ( (magic & 0xFFFFFFF0) == 0x184D2A50 )
			{
				// skippable frame
				uint size = ReadU32( src, ip + 4 );
				ip += 8 + (int)size;
				continue;
			}

			if ( magic != Magic )
				throw new InvalidOperationException( $"Bad zstd magic {magic:X8}" );

			ip = DecodeFrame( src, ip + 4, end );
		}

		return _outPos - dstOffset;
	}

	public static byte[] Decompress( byte[] src, int srcOffset, int srcLength, int decompressedSize )
	{
		var dst = new byte[decompressedSize];
		new ZstdDecoder().Decompress( src, srcOffset, srcLength, dst, 0 );
		return dst;
	}

	int DecodeFrame( byte[] src, int ip, int end )
	{
		byte fhd = src[ip++];
		int fcsFlag = fhd >> 6;
		bool singleSegment = (fhd & 0x20) != 0;
		bool checksum = (fhd & 0x04) != 0;
		int dictIdFlag = fhd & 3;

		if ( !singleSegment ) ip++; // window descriptor

		int dictIdSize = dictIdFlag switch { 0 => 0, 1 => 1, 2 => 2, _ => 4 };
		if ( dictIdSize > 0 )
		{
			uint dictId = 0;
			for ( int i = 0; i < dictIdSize; i++ ) dictId |= (uint)src[ip + i] << (8 * i);
			if ( dictId != 0 ) throw new NotSupportedException( "zstd dictionaries are not supported" );
			ip += dictIdSize;
		}

		int fcsSize = fcsFlag switch { 0 => singleSegment ? 1 : 0, 1 => 2, 2 => 4, _ => 8 };
		ip += fcsSize;

		_outStart = _outPos;
		_rep[0] = 1; _rep[1] = 4; _rep[2] = 8;
		_huf = null;
		_llTable = _ofTable = _mlTable = null;

		while ( true )
		{
			if ( ip + 3 > end ) throw new InvalidOperationException( "Truncated zstd block header" );
			int header = src[ip] | (src[ip + 1] << 8) | (src[ip + 2] << 16);
			ip += 3;

			bool last = (header & 1) != 0;
			int type = (header >> 1) & 3;
			int size = header >> 3;

			switch ( type )
			{
				case 0: // raw
					EnsureOut( size );
					Buffer.BlockCopy( src, ip, _out, _outPos, size );
					_outPos += size;
					ip += size;
					break;
				case 1: // RLE
					EnsureOut( size );
					_out.AsSpan( _outPos, size ).Fill( src[ip] );
					_outPos += size;
					ip += 1;
					break;
				case 2:
					DecodeCompressedBlock( src, ip, size );
					ip += size;
					break;
				default:
					throw new InvalidOperationException( "Reserved zstd block type" );
			}

			if ( last ) break;
		}

		if ( checksum ) ip += 4;
		return ip;
	}

	void EnsureOut( int count )
	{
		if ( _outPos + count > _out.Length )
			throw new InvalidOperationException( "zstd output overflow" );
	}

	void DecodeCompressedBlock( byte[] src, int ip, int blockSize )
	{
		int end = ip + blockSize;
		ip = DecodeLiterals( src, ip, end );
		DecodeSequences( src, ip, end );
	}

	int DecodeLiterals( byte[] src, int ip, int end )
	{
		int b0 = src[ip];
		int type = b0 & 3;
		int sizeFormat = (b0 >> 2) & 3;

		if ( type == 0 || type == 1 )
		{
			int regen;
			switch ( sizeFormat )
			{
				case 0:
				case 2:
					regen = b0 >> 3; ip += 1; break;
				case 1:
					regen = (b0 >> 4) | (src[ip + 1] << 4); ip += 2; break;
				default:
					regen = (b0 >> 4) | (src[ip + 1] << 4) | (src[ip + 2] << 12); ip += 3; break;
			}

			EnsureLiterals( regen );
			if ( type == 0 )
			{
				Buffer.BlockCopy( src, ip, _literals, 0, regen );
				ip += regen;
			}
			else
			{
				_literals.AsSpan( 0, regen ).Fill( src[ip] );
				ip += 1;
			}
			_literalsLen = regen;
			return ip;
		}

		int regenSize, compSize, streams;
		switch ( sizeFormat )
		{
			case 0:
			case 1:
				{
					streams = sizeFormat == 0 ? 1 : 4;
					uint v = (uint)(b0 | (src[ip + 1] << 8) | (src[ip + 2] << 16));
					regenSize = (int)((v >> 4) & 0x3FF);
					compSize = (int)((v >> 14) & 0x3FF);
					ip += 3;
					break;
				}
			case 2:
				{
					streams = 4;
					uint v = ReadU32( src, ip );
					regenSize = (int)((v >> 4) & 0x3FFF);
					compSize = (int)((v >> 18) & 0x3FFF);
					ip += 4;
					break;
				}
			default:
				{
					streams = 4;
					ulong v = ReadU32( src, ip ) | ((ulong)src[ip + 4] << 32);
					regenSize = (int)((v >> 4) & 0x3FFFF);
					compSize = (int)((v >> 22) & 0x3FFFF);
					ip += 5;
					break;
				}
		}

		int litEnd = ip + compSize;
		if ( type == 2 )
		{
			_huf = new HuffmanTable();
			ip = _huf.ReadTable( src, ip, litEnd );
		}
		else if ( _huf == null )
		{
			throw new InvalidOperationException( "Treeless literals without previous huffman table" );
		}

		EnsureLiterals( regenSize );
		_literalsLen = regenSize;

		if ( streams == 1 )
		{
			_huf.DecodeStream( src, ip, litEnd, _literals, 0, regenSize );
		}
		else
		{
			int s1 = src[ip] | (src[ip + 1] << 8);
			int s2 = src[ip + 2] | (src[ip + 3] << 8);
			int s3 = src[ip + 4] | (src[ip + 5] << 8);
			int p = ip + 6;
			int segment = (regenSize + 3) / 4;

			_huf.DecodeStream( src, p, p + s1, _literals, 0, segment ); p += s1;
			_huf.DecodeStream( src, p, p + s2, _literals, segment, segment ); p += s2;
			_huf.DecodeStream( src, p, p + s3, _literals, segment * 2, segment ); p += s3;
			_huf.DecodeStream( src, p, litEnd, _literals, segment * 3, regenSize - segment * 3 );
		}

		return litEnd;
	}

	void EnsureLiterals( int size )
	{
		if ( _literals.Length < size ) _literals = new byte[size];
	}

	static readonly short[] LlDefault = { 4, 3, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 1, 1, 1, 2, 2, 2, 2, 2, 2, 2, 2, 2, 3, 2, 1, 1, 1, 1, 1, -1, -1, -1, -1 };
	static readonly short[] MlDefault = { 1, 4, 3, 2, 2, 2, 2, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, -1, -1, -1, -1, -1, -1, -1 };
	static readonly short[] OfDefault = { 1, 1, 1, 1, 1, 1, 2, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, -1, -1, -1, -1, -1 };

	static readonly FseTable LlDefaultTable = FseTable.Build( LlDefault, 6 );
	static readonly FseTable MlDefaultTable = FseTable.Build( MlDefault, 6 );
	static readonly FseTable OfDefaultTable = FseTable.Build( OfDefault, 5 );

	static readonly int[] LlBase = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 18, 20, 22, 24, 28, 32, 40, 48, 64, 128, 256, 512, 1024, 2048, 4096, 8192, 16384, 32768, 65536 };
	static readonly byte[] LlBits = { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 3, 3, 4, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };
	static readonly int[] MlBase = {
		3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34,
		35, 37, 39, 41, 43, 47, 51, 59, 67, 83, 99, 131, 259, 515, 1027, 2051, 4099, 8195, 16387, 32771, 65539 };
	static readonly byte[] MlBits = {
		0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
		1, 1, 1, 1, 2, 2, 3, 3, 4, 4, 5, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };

	void DecodeSequences( byte[] src, int ip, int end )
	{
		int nbSeq;
		int b0 = src[ip++];
		if ( b0 == 0 )
		{
			CopyLiterals( 0, _literalsLen );
			return;
		}
		if ( b0 < 128 ) nbSeq = b0;
		else if ( b0 < 255 ) nbSeq = ((b0 - 128) << 8) + src[ip++];
		else { nbSeq = src[ip] + (src[ip + 1] << 8) + 0x7F00; ip += 2; }

		int modes = src[ip++];
		ip = ReadSeqTable( src, ip, end, (modes >> 6) & 3, 35, 9, LlDefaultTable, ref _llTable );
		ip = ReadSeqTable( src, ip, end, (modes >> 4) & 3, 31, 8, OfDefaultTable, ref _ofTable );
		ip = ReadSeqTable( src, ip, end, (modes >> 2) & 3, 52, 9, MlDefaultTable, ref _mlTable );

		var br = new BackwardBitReader( src, ip, end );
		int llState = (int)br.ReadBits( _llTable.Log );
		int ofState = (int)br.ReadBits( _ofTable.Log );
		int mlState = (int)br.ReadBits( _mlTable.Log );

		int litPos = 0;
		var ll = _llTable; var of = _ofTable; var ml = _mlTable;

		for ( int i = 0; i < nbSeq; i++ )
		{
			int ofCode = of.Symbol[ofState];
			int mlCode = ml.Symbol[mlState];
			int llCode = ll.Symbol[llState];

			// An offset has 31 bits at most, and a length 16: two fit in what's loaded at a time.
			ulong bits = br.Load();
			int ofBits = ofCode, mlBits = MlBits[mlCode], llBits = LlBits[llCode];
			int offsetValue = (int)((1u << ofBits) + Top( bits, ofBits ));
			int matchLength = MlBase[mlCode] + (int)Top( bits << ofBits, mlBits );
			br.Consume( ofBits + mlBits );
			bits = br.Load();
			int literalLength = LlBase[llCode] + (int)Top( bits, llBits );
			br.Consume( llBits );
			bits <<= llBits;

			int offset;
			if ( offsetValue > 3 )
			{
				offset = offsetValue - 3;
				_rep[2] = _rep[1]; _rep[1] = _rep[0]; _rep[0] = offset;
			}
			else
			{
				int idx = offsetValue;
				if ( literalLength == 0 ) idx++;

				switch ( idx )
				{
					case 1:
						offset = _rep[0];
						break;
					case 2:
						offset = _rep[1];
						_rep[1] = _rep[0]; _rep[0] = offset;
						break;
					case 3:
						offset = _rep[2];
						_rep[2] = _rep[1]; _rep[1] = _rep[0]; _rep[0] = offset;
						break;
					default:
						offset = _rep[0] - 1;
						if ( offset == 0 ) offset = 1;
						_rep[2] = _rep[1]; _rep[1] = _rep[0]; _rep[0] = offset;
						break;
				}
			}

			if ( i != nbSeq - 1 )
			{
				// The three have 26 bits at most between them.
				int llNext = ll.NbBits[llState], mlNext = ml.NbBits[mlState], ofNext = of.NbBits[ofState];
				llState = ll.NewState[llState] + (int)Top( bits, llNext );
				bits <<= llNext;
				mlState = ml.NewState[mlState] + (int)Top( bits, mlNext );
				bits <<= mlNext;
				ofState = of.NewState[ofState] + (int)Top( bits, ofNext );
				br.Consume( llNext + mlNext + ofNext );
			}

			CopyLiterals( litPos, literalLength );
			litPos += literalLength;

			EnsureOut( matchLength );
			int from = _outPos - offset;
			if ( from < 0 ) throw new InvalidOperationException( "zstd match offset out of range" );

			// One longer than its offset repeats what it has just written: each copy is of all there is so far.
			for ( int left = matchLength; left > 0; )
			{
				int run = Math.Min( _outPos - from, left );
				_out.AsSpan( from, run ).CopyTo( _out.AsSpan( _outPos ) );
				_outPos += run;
				left -= run;
			}
		}

		CopyLiterals( litPos, _literalsLen - litPos );
	}

	// The first bits of what's loaded.
	static uint Top( ulong bits, int count ) => (uint)(bits >> 1 >> (63 - count));

	void CopyLiterals( int from, int count )
	{
		if ( count <= 0 ) return;
		EnsureOut( count );
		_literals.AsSpan( from, count ).CopyTo( _out.AsSpan( _outPos ) );
		_outPos += count;
	}

	static int ReadSeqTable( byte[] src, int ip, int end, int mode, int maxSymbol, int maxLog, FseTable defaultTable, ref FseTable table )
	{
		switch ( mode )
		{
			case 0:
				table = defaultTable;
				return ip;
			case 1:
				table = FseTable.Rle( src[ip] );
				return ip + 1;
			case 2:
				{
					var norm = new short[maxSymbol + 1];
					int consumed = FseTable.ReadNCount( src, ip, end, norm, maxSymbol, out int log );
					if ( log > maxLog ) throw new InvalidOperationException( "zstd FSE table log too large" );
					table = FseTable.Build( norm, log );
					return ip + consumed;
				}
			default:
				if ( table == null ) throw new InvalidOperationException( "zstd repeat table without previous table" );
				return ip;
		}
	}

	internal static uint ReadU32( byte[] b, int p ) => BinaryPrimitives.ReadUInt32LittleEndian( b.AsSpan( p ) );

	internal static int HighBit( uint v ) => BitOperations.Log2( v );
}

internal struct BackwardBitReader
{
	readonly byte[] _buf;
	readonly int _start;
	long _bitsRemaining; // unread bits, counted from bit 0 of _buf[_start]

	public BackwardBitReader( byte[] buf, int start, int end )
	{
		_buf = buf;
		_start = start;
		if ( end <= start ) throw new InvalidOperationException( "Empty zstd bitstream" );
		int last = buf[end - 1];
		if ( last == 0 ) throw new InvalidOperationException( "Bad zstd bitstream padding" );
		_bitsRemaining = (long)(end - start - 1) * 8 + ZstdDecoder.HighBit( (uint)last );
	}

	public long BitsRemaining => _bitsRemaining;

	/// <summary>How many bits are there to use of those loaded at a time.</summary>
	public const int Loaded = 57;

	/// <summary>The next bits, the first of them on top; clear past the last.</summary>
	public ulong Load()
	{
		if ( _bitsRemaining <= 0 ) return 0;
		// They lie in the 8 bytes up to the one that holds the first.
		int end = _start + (int)((_bitsRemaining + 7) >> 3);
		int unused = (int)(-_bitsRemaining & 7);
		if ( _bitsRemaining >= 64 ) return BinaryPrimitives.ReadUInt64LittleEndian( _buf.AsSpan( end - 8 ) ) << unused;
		ulong v = 0;
		for ( int i = _start; i < end; i++ ) v = v >> 8 | (ulong)_buf[i] << 56;
		return v << unused;
	}

	public void Consume( int n ) => _bitsRemaining -= n;

	public uint ReadBits( int n )
	{
		uint v = (uint)(Load() >> 1 >> (63 - n));
		_bitsRemaining -= n;
		return v;
	}
}

internal sealed class FseTable
{
	public int Log;
	public byte[] Symbol;
	public byte[] NbBits;
	public int[] NewState;

	public static FseTable Rle( byte symbol ) => new()
	{
		Log = 0,
		Symbol = new[] { symbol },
		NbBits = new byte[1],
		NewState = new int[1]
	};

	public static FseTable Build( short[] norm, int log )
	{
		int size = 1 << log;
		var t = new FseTable { Log = log, Symbol = new byte[size], NbBits = new byte[size], NewState = new int[size] };
		var next = new int[norm.Length];
		int high = size - 1;

		for ( int s = 0; s < norm.Length; s++ )
		{
			if ( norm[s] == -1 )
			{
				t.Symbol[high--] = (byte)s;
				next[s] = 1;
			}
			else
			{
				next[s] = norm[s];
			}
		}

		int pos = 0;
		int step = (size >> 1) + (size >> 3) + 3;
		int mask = size - 1;
		for ( int s = 0; s < norm.Length; s++ )
		{
			for ( int i = 0; i < norm[s]; i++ )
			{
				t.Symbol[pos] = (byte)s;
				do pos = (pos + step) & mask; while ( pos > high );
			}
		}

		for ( int u = 0; u < size; u++ )
		{
			int s = t.Symbol[u];
			int ns = next[s]++;
			int nb = log - ZstdDecoder.HighBit( (uint)ns );
			t.NbBits[u] = (byte)nb;
			t.NewState[u] = (ns << nb) - size;
		}

		return t;
	}

	// Reads an FSE normalized count table, returning the bytes consumed.
	public static int ReadNCount( byte[] src, int ip, int end, short[] norm, int maxSymbol, out int tableLog )
	{
		long bitPos = 0;
		uint Peek32()
		{
			int byteIndex = ip + (int)(bitPos >> 3);
			ulong v = 0;
			for ( int i = 0; i < 8 && byteIndex + i < end; i++ ) v |= (ulong)src[byteIndex + i] << (8 * i);
			return (uint)(v >> (int)(bitPos & 7));
		}

		uint bits = Peek32();
		int nbBits = (int)(bits & 0xF) + 5;
		bitPos += 4;
		tableLog = nbBits;

		int remaining = (1 << nbBits) + 1;
		int threshold = 1 << nbBits;
		nbBits++;
		int symbol = 0;
		bool previous0 = false;

		while ( remaining > 1 && symbol <= maxSymbol )
		{
			if ( previous0 )
			{
				int n0 = symbol;
				while ( true )
				{
					uint r = Peek32() & 3;
					bitPos += 2;
					n0 += (int)r;
					if ( r != 3 ) break;
				}
				if ( n0 > maxSymbol + 1 ) throw new InvalidOperationException( "zstd FSE zero run too long" );
				while ( symbol < n0 ) norm[symbol++] = 0;
				if ( symbol > maxSymbol ) break;
			}

			bits = Peek32();
			int max = (2 * threshold - 1) - remaining;
			int count;
			if ( (bits & (threshold - 1)) < max )
			{
				count = (int)(bits & (threshold - 1));
				bitPos += nbBits - 1;
			}
			else
			{
				count = (int)(bits & (2 * threshold - 1));
				if ( count >= threshold ) count -= max;
				bitPos += nbBits;
			}

			count--;
			remaining -= count < 0 ? -count : count;
			norm[symbol++] = (short)count;
			previous0 = count == 0;

			while ( remaining < threshold )
			{
				nbBits--;
				threshold >>= 1;
			}
		}

		if ( remaining != 1 ) throw new InvalidOperationException( "zstd FSE normalized counts are corrupt" );
		while ( symbol < norm.Length ) norm[symbol++] = 0;

		return (int)((bitPos + 7) >> 3);
	}
}

internal sealed class HuffmanTable
{
	int _maxBits;
	// By the next bits of a stream: the symbol they start with, and above it how many bits that takes.
	ushort[] _codes;

	public int ReadTable( byte[] src, int ip, int end )
	{
		var weights = new byte[256];
		int numWeights;
		int header = src[ip++];

		if ( header < 128 )
		{
			int compSize = header;
			var norm = new short[256];
			int consumed = FseTable.ReadNCount( src, ip, ip + compSize, norm, 255, out int log );
			if ( log > 6 ) throw new InvalidOperationException( "zstd huffman weight table log too large" );
			var fse = FseTable.Build( norm, log );

			var br = new BackwardBitReader( src, ip + consumed, ip + compSize );
			int s1 = (int)br.ReadBits( log );
			int s2 = (int)br.ReadBits( log );
			numWeights = 0;

			while ( true )
			{
				weights[numWeights++] = fse.Symbol[s1];
				s1 = fse.NewState[s1] + (int)br.ReadBits( fse.NbBits[s1] );
				if ( br.BitsRemaining < 0 )
				{
					weights[numWeights++] = fse.Symbol[s2];
					break;
				}

				weights[numWeights++] = fse.Symbol[s2];
				s2 = fse.NewState[s2] + (int)br.ReadBits( fse.NbBits[s2] );
				if ( br.BitsRemaining < 0 )
				{
					weights[numWeights++] = fse.Symbol[s1];
					break;
				}

				if ( numWeights > 254 ) throw new InvalidOperationException( "zstd too many huffman weights" );
			}

			ip += compSize;
		}
		else
		{
			numWeights = header - 127;
			for ( int i = 0; i < numWeights; i += 2 )
			{
				int b = src[ip + i / 2];
				weights[i] = (byte)(b >> 4);
				if ( i + 1 < numWeights ) weights[i + 1] = (byte)(b & 0xF);
			}
			ip += (numWeights + 1) / 2;
		}

		// Compute the implied last weight.
		uint sum = 0;
		for ( int i = 0; i < numWeights; i++ )
			if ( weights[i] > 0 ) sum += 1u << (weights[i] - 1);

		int maxBits = ZstdDecoder.HighBit( sum ) + 1;
		uint rest = (1u << maxBits) - sum;
		if ( (rest & (rest - 1)) != 0 ) throw new InvalidOperationException( "zstd huffman weights don't sum to a power of two" );
		weights[numWeights++] = (byte)(ZstdDecoder.HighBit( rest ) + 1);

		_maxBits = maxBits;
		int size = 1 << maxBits;
		_codes = new ushort[size];

		var rankCount = new int[maxBits + 2];
		for ( int i = 0; i < numWeights; i++ ) rankCount[weights[i]]++;

		var rankStart = new int[maxBits + 2];
		int next = 0;
		for ( int w = 1; w <= maxBits; w++ )
		{
			rankStart[w] = next;
			next += rankCount[w] << (w - 1);
		}

		for ( int s = 0; s < numWeights; s++ )
		{
			int w = weights[s];
			if ( w == 0 ) continue;
			int len = 1 << (w - 1);
			int nb = maxBits + 1 - w;
			_codes.AsSpan( rankStart[w], len ).Fill( (ushort)(s | nb << 8) );
			rankStart[w] += len;
		}

		return ip;
	}

	public void DecodeStream( byte[] src, int start, int end, byte[] dst, int dstOffset, int count )
	{
		var br = new BackwardBitReader( src, start, end );
		var to = dst.AsSpan( dstOffset, count );
		var codes = _codes;
		int shift = 64 - _maxBits, atOnce = BackwardBitReader.Loaded / _maxBits;
		for ( int i = 0; i < to.Length; )
		{
			ulong bits = br.Load();
			int used = 0;
			for ( int last = Math.Min( i + atOnce, to.Length ); i < last; i++ )
			{
				int code = codes[(int)(bits >> shift)];
				to[i] = (byte)code;
				bits <<= code >> 8;
				used += code >> 8;
			}
			br.Consume( used );
		}
	}
}
