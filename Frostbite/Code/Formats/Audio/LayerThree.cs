using System;

namespace Frostbite.Audio;

/// <summary>
/// Decodes MPEG-1 and MPEG-2 Layer III sound, one or two channels, a granule of 576 samples at a time: spectral lines,
/// Huffman coded in bands with a scale each, turned back into samples by a cosine transform and a filter bank. Granules are
/// decoded in order. Intensity stereo isn't read. Adapted from minimp3.
/// </summary>
sealed partial class LayerThree
{
	public const int GranuleSamples = 576;

	const int Subbands = 32, SubbandLines = 18, HalfBlock = 9;

	enum Block { Normal, Start, Short, Stop }

	sealed class Channel
	{
		// The channel's part of the granule being read.
		public int Bits, Pairs, Gain, ScaleBits;
		public Block Block;
		public bool Mixed, Boost, CoarseScales, FlatQuads;
		public byte[] Bands;
		public readonly int[] Tables = new int[3], RegionBands = new int[3], BlockGain = new int[3];
		public readonly float[] Lines = new float[GranuleSamples];

		// What the next granule builds on.
		public readonly int[] Scales = new int[MaxBands];
		public readonly float[] Overlap = new float[Subbands * HalfBlock];
		public readonly float[] Filter = new float[(HistorySlots + SubbandLines) * Subbands];
	}

	const int MaxBands = 40, HistorySlots = 15;

	readonly Channel[] _channels;
	readonly float[] _bandScale = new float[MaxBands], _scratch = new float[GranuleSamples];
	readonly int _rate;
	readonly bool _isMpeg2;

	int MixedLongBands => _isMpeg2 ? 6 : 8;

	byte[] _data;
	int _at, _end;

	/// <param name="rate">Which rate the sound has: MPEG-1's 44100, 48000 and 32000 Hz, then MPEG-2's halves of them.</param>
	public LayerThree( int channels, int rate )
	{
		_channels = new Channel[channels];
		for ( int c = 0; c < channels; c++ ) _channels[c] = new Channel();
		_rate = rate;
		_isMpeg2 = rate >= 3;
	}

	/// <summary>
	/// Decodes the granule whose side information starts at a bit, up to an ending byte. Samples are written a channel after the other.
	/// </summary>
	/// <param name="reuse">For each channel, four bits: the runs of scales kept from the granule before, the lowest in the top bit.</param>
	public bool Decode( byte[] data, int bit, int end, int[] reuse, bool midSide, short[] output )
	{
		_data = data;
		_at = bit;
		_end = Math.Min( end, data.Length );

		foreach ( var channel in _channels )
			if ( !ReadSide( channel ) ) return false;

		int bits = 0;
		foreach ( var channel in _channels ) bits += channel.Bits;
		if ( _at + bits > _end * 8 ) return false;

		for ( int c = 0; c < _channels.Length; c++ )
		{
			int next = _at + _channels[c].Bits;
			ReadScales( _channels[c], reuse[c], midSide );
			ReadLines( _channels[c], next );
			_at = next;
		}

		if ( midSide && _channels.Length == 2 )
		{
			float[] left = _channels[0].Lines, right = _channels[1].Lines;
			for ( int i = 0; i < GranuleSamples; i++ )
				(left[i], right[i]) = (left[i] + right[i], left[i] - right[i]);
		}

		for ( int c = 0; c < _channels.Length; c++ )
		{
			Transform( _channels[c] );
			Synthesize( _channels[c], output.AsSpan( c * GranuleSamples, GranuleSamples ) );
		}
		return true;
	}

	uint Peek( int count )
	{
		int at = _at >> 3;
		uint bits = 0;
		for ( int i = at; i < at + 4; i++ ) bits = bits << 8 | (i < _end ? _data[i] : 0u);
		return bits << (_at & 7) >> (32 - count);
	}

	int Read( int count )
	{
		if ( count == 0 ) return 0;
		int bits = (int)Peek( count );
		_at += count;
		return bits;
	}

	bool ReadFlag() => Read( 1 ) != 0;

	bool ReadSide( Channel channel )
	{
		channel.Bits = Read( 12 );
		channel.Pairs = Read( 9 );
		if ( channel.Pairs > GranuleSamples / 2 ) return false;
		channel.Gain = Read( 8 );
		channel.ScaleBits = Read( _isMpeg2 ? 9 : 4 );
		channel.Block = Block.Normal;
		channel.Mixed = false;

		if ( ReadFlag() )
		{
			channel.Block = (Block)Read( 2 );
			if ( channel.Block == Block.Normal ) return false;
			channel.Mixed = ReadFlag();
			channel.Tables[0] = Read( 5 );
			channel.Tables[1] = Read( 5 );
			for ( int i = 0; i < 3; i++ ) channel.BlockGain[i] = Read( 3 );
			channel.RegionBands[0] = channel.Block == Block.Short && !channel.Mixed ? 9 : 8;
			channel.RegionBands[1] = MaxBands;
		}
		else
		{
			for ( int i = 0; i < 3; i++ ) channel.Tables[i] = Read( 5 );
			channel.RegionBands[0] = Read( 4 ) + 1;
			channel.RegionBands[1] = Read( 3 ) + 1;
			channel.RegionBands[2] = MaxBands;
		}

		channel.Boost = _isMpeg2 ? channel.ScaleBits >= 500 : ReadFlag();
		channel.CoarseScales = ReadFlag();
		channel.FlatQuads = ReadFlag();
		channel.Bands = (channel.Block != Block.Short ? LongBands : channel.Mixed ? MixedBands : ShortBands)[_rate];
		return true;
	}

	// Each band's scale, the bands split into four runs. Short blocks have three of each band, one for each of their transforms.
	void ReadScales( Channel channel, int reuse, bool midSide )
	{
		bool isShort = channel.Block == Block.Short;
		int longBands = !isShort ? 22 : !channel.Mixed ? 0 : MixedLongBands, bands = !isShort ? 22 : channel.Mixed ? longBands + 30 : 39;
		int split = 0;
		Span<int> bits = stackalloc int[4];
		if ( _isMpeg2 ) split = 1 + SplitScaleBits( channel.ScaleBits, bits );
		else
		{
			bits[0] = bits[1] = LowScaleBits[channel.ScaleBits];
			bits[2] = bits[3] = HighScaleBits[channel.ScaleBits];
		}
		var runs = (!isShort ? LongRuns : channel.Mixed ? MixedRuns : ShortRuns)[split];
		var scales = channel.Scales;

		for ( int run = 0, band = 0; run < 4; band += runs[run++] )
		{
			if ( (reuse & 8 >> run) != 0 ) continue;
			for ( int i = 0; i < runs[run]; i++ ) scales[band + i] = Read( bits[run] );
		}

		// The highest bands have no scale of their own.
		int coded = runs[0] + runs[1] + runs[2] + runs[3];
		Array.Clear( scales, coded, MaxBands - coded );

		// Scales and gains are in steps of a quarter of a power of two.
		int shift = channel.CoarseScales ? 2 : 1, gain = channel.Gain - 214 - (midSide ? 2 : 0);
		for ( int band = 0; band < bands; band++ )
		{
			int steps = scales[band] << shift;
			if ( band >= longBands ) steps += channel.BlockGain[(band - longBands) % 3] << 3;
			else if ( !isShort && channel.Boost ) steps += HighBoost[band] << shift;
			_bandScale[band] = MathF.Pow( 2, (gain - steps) / 4f );
		}
	}

	// MPEG-2 packs the bits of each run's scales into one number, whose size also says how the bands are split into runs.
	static int SplitScaleBits( int number, Span<int> bits )
	{
		if ( number < 400 )
		{
			(bits[0], bits[1], bits[2], bits[3]) = (number / 80, number / 16 % 5, number / 4 % 4, number % 4);
			return 0;
		}
		if ( number < 500 )
		{
			number -= 400;
			(bits[0], bits[1], bits[2], bits[3]) = (number / 20, number / 4 % 5, number % 4, 0);
			return 1;
		}
		number -= 500;
		(bits[0], bits[1], bits[2], bits[3]) = (number / 3, number % 3, 0, 0);
		return 2;
	}

	void ReadLines( Channel channel, int end )
	{
		var lines = channel.Lines;
		var bands = channel.Bands;
		Array.Clear( lines, 0, lines.Length );

		int line = 0, band = 0, pairs = channel.Pairs;
		for ( int region = 0; pairs > 0; region++ )
		{
			int table = HuffmanTables[channel.Tables[region]], escapeBits = EscapeBits[channel.Tables[region]];
			for ( int left = channel.RegionBands[region]; left > 0 && pairs > 0; left-- )
			{
				float scale = _bandScale[band];
				int width = bands[band++] / 2;
				for ( int i = Math.Min( width, pairs ); i > 0; i-- )
				{
					if ( _at > end ) return;
					int pair = ReadCode( table );
					lines[line++] = ReadLine( pair & 15, escapeBits ) * scale;
					lines[line++] = ReadLine( pair >> 4 & 15, escapeBits ) * scale;
				}
				pairs -= width;
			}
		}

		// Beyond the pairs come fours of lines that are -1, 0 or 1, for as long as there are bits.
		int pairsLeft = -pairs;
		float unit = band > 0 ? _bandScale[band - 1] : 0;
		while ( true )
		{
			int four = ReadFour( channel.FlatQuads );
			if ( _at > end ) return;
			for ( int half = 0; half < 2; half++, line += 2 )
			{
				if ( pairsLeft-- == 0 )
				{
					if ( bands[band] == 0 ) return;
					pairsLeft = bands[band] / 2 - 1;
					unit = _bandScale[band++];
				}
				for ( int i = 0; i < 2; i++ )
					if ( (four & 8 >> (half * 2 + i)) != 0 ) lines[line + i] = ReadFlag() ? -unit : unit;
			}
		}
	}

	// Codes are looked up five bits at a time, a negative entry leading to the next table and its size.
	int ReadCode( int table )
	{
		int width = 5, entry = Huffman[table + (int)Peek( width )];
		while ( entry < 0 )
		{
			_at += width;
			width = entry & 7;
			entry = Huffman[table + (int)Peek( width ) - (entry >> 3)];
		}
		_at += entry >> 8;
		return entry;
	}

	float ReadLine( int size, int escapeBits )
	{
		if ( size == 15 && escapeBits > 0 ) size += Read( escapeBits );
		if ( size == 0 ) return 0;
		return ReadFlag() ? -Powers[size] : Powers[size];
	}

	int ReadFour( bool flat )
	{
		int entry = flat ? FlatFours[Peek( 4 )] : Fours[Peek( 4 )];
		if ( (entry & 8) == 0 )
		{
			_at += 4;
			entry = Fours[(entry >> 3) + (int)Peek( entry & 3 )];
			_at -= 4;
		}
		_at += entry & 7;
		return entry >> 4;
	}

	void Transform( Channel channel )
	{
		var lines = channel.Lines;
		bool isShort = channel.Block == Block.Short;
		int mixedSubbands = channel.Mixed ? 2 : 0, longSubbands = isShort ? mixedSubbands : Subbands;

		if ( isShort ) Interleave( lines, longSubbands * SubbandLines, channel.Bands, channel.Mixed ? MixedLongBands : 0 );

		// Neighbouring subbands leak into each other, which the encoder has undone.
		for ( int edge = SubbandLines; edge < longSubbands * SubbandLines; edge += SubbandLines )
			for ( int i = 0; i < 8; i++ )
			{
				float above = lines[edge + i], below = lines[edge - 1 - i];
				lines[edge + i] = above * AliasKeep[i] - below * AliasMix[i];
				lines[edge - 1 - i] = above * AliasMix[i] + below * AliasKeep[i];
			}

		for ( int subband = 0; subband < Subbands; subband++ )
		{
			var part = lines.AsSpan( subband * SubbandLines, SubbandLines );
			var overlap = channel.Overlap.AsSpan( subband * HalfBlock, HalfBlock );
			if ( subband >= longSubbands ) ShortTransform( part, overlap );
			else LongTransform( part, overlap, channel.Block == Block.Stop && subband >= mixedSubbands ? StopWindow : LongWindow );

			if ( subband % 2 == 1 )
				for ( int i = 1; i < SubbandLines; i += 2 ) part[i] = -part[i];
		}
	}

	// Short blocks are coded a transform after the other in each band, and transformed line by line.
	void Interleave( float[] lines, int start, byte[] bands, int band )
	{
		int from = start, to = 0;
		for ( ; bands[band] != 0; band += 3 )
		{
			int width = bands[band];
			for ( int i = 0; i < width; i++, from++ )
				for ( int block = 0; block < 3; block++ )
					_scratch[to++] = lines[from + block * width];
			from += 2 * width;
		}
		Array.Copy( _scratch, 0, lines, start, to );
	}

	static void LongTransform( Span<float> x, Span<float> overlap, float[] window )
	{
		Span<float> cos = stackalloc float[9], sin = stackalloc float[9];
		cos[0] = -x[0];
		sin[0] = x[17];
		for ( int i = 0; i < 4; i++ )
		{
			sin[8 - 2 * i] = x[4 * i + 1] - x[4 * i + 2];
			cos[1 + 2 * i] = x[4 * i + 1] + x[4 * i + 2];
			sin[7 - 2 * i] = x[4 * i + 4] - x[4 * i + 3];
			cos[2 + 2 * i] = -(x[4 * i + 3] + x[4 * i + 4]);
		}
		Cosine9( cos );
		Cosine9( sin );
		for ( int i = 1; i < 9; i += 2 ) sin[i] = -sin[i];

		for ( int i = 0; i < 9; i++ )
		{
			float last = overlap[i], sum = cos[i] * LongTwiddle[9 + i] + sin[i] * LongTwiddle[i];
			overlap[i] = cos[i] * LongTwiddle[i] - sin[i] * LongTwiddle[9 + i];
			x[i] = last * window[i] - sum * window[9 + i];
			x[17 - i] = last * window[9 + i] + sum * window[i];
		}
	}

	static void Cosine9( Span<float> y )
	{
		float s0 = y[0], s2 = y[2], s4 = y[4], s6 = y[6], s8 = y[8];
		float t0 = s0 + s6 * 0.5f;
		s0 -= s6;
		float t4 = (s4 + s2) * 0.93969262f;
		float t2 = (s8 + s2) * 0.76604444f;
		s6 = (s4 - s8) * 0.17364818f;
		s4 += s8 - s2;
		s2 = s0 - s4 * 0.5f;
		y[4] = s4 + s0;
		s8 = t0 - t2 + s6;
		s0 = t0 - t4 + t2;
		s4 = t0 + t4 - s6;

		float s1 = y[1], s3 = y[3], s5 = y[5], s7 = y[7];
		s3 *= 0.86602540f;
		t0 = (s5 + s1) * 0.98480775f;
		t4 = (s5 - s7) * 0.34202014f;
		t2 = (s1 + s7) * 0.64278761f;
		s1 = (s1 - s5 - s7) * 0.86602540f;
		s5 = t0 - s3 - t2;
		s7 = t4 - s3 - t0;
		s3 = t4 + s3 - t2;

		y[0] = s4 - s7;
		y[1] = s2 + s1;
		y[2] = s0 - s3;
		y[3] = s8 + s5;
		y[5] = s8 - s5;
		y[6] = s0 + s3;
		y[7] = s2 - s1;
		y[8] = s4 + s7;
	}

	static void ShortTransform( Span<float> x, Span<float> overlap )
	{
		Span<float> lines = stackalloc float[SubbandLines];
		x.CopyTo( lines );
		overlap[..6].CopyTo( x );
		ShortBlock( lines, x.Slice( 6, 6 ), overlap[6..] );
		ShortBlock( lines[1..], x.Slice( 12, 6 ), overlap[6..] );
		ShortBlock( lines[2..], overlap[..6], overlap[6..] );
	}

	static void ShortBlock( Span<float> x, Span<float> to, Span<float> overlap )
	{
		Span<float> cos = stackalloc float[3], sin = stackalloc float[3];
		Cosine3( -x[0], x[6] + x[3], x[12] + x[9], cos );
		Cosine3( x[15], x[12] - x[9], x[6] - x[3], sin );
		sin[1] = -sin[1];
		for ( int i = 0; i < 3; i++ )
		{
			float last = overlap[i], sum = cos[i] * ShortTwiddle[3 + i] + sin[i] * ShortTwiddle[i];
			overlap[i] = cos[i] * ShortTwiddle[i] - sin[i] * ShortTwiddle[3 + i];
			to[i] = last * ShortTwiddle[2 - i] - sum * ShortTwiddle[5 - i];
			to[5 - i] = last * ShortTwiddle[5 - i] + sum * ShortTwiddle[2 - i];
		}
	}

	static void Cosine3( float x0, float x1, float x2, Span<float> to )
	{
		float m = x1 * 0.86602540f, a = x0 - x2 * 0.5f;
		to[1] = x0 + x2;
		to[0] = a + m;
		to[2] = a - m;
	}

	// The filter bank: each slot of 32 subband values gives 32 samples, through a window over the last sixteen slots.
	static void Synthesize( Channel channel, Span<short> output )
	{
		var lines = channel.Lines;
		var filter = channel.Filter;
		for ( int slot = 0; slot < SubbandLines; slot++ ) SlotCosine( lines, slot );

		for ( int slot = 0; slot < SubbandLines; slot += 2 )
		{
			int z = (HistorySlots + slot) * Subbands;
			var to = output.Slice( slot * Subbands, 2 * Subbands );
			filter[z + 30] = lines[slot + 18 * 16];
			filter[z + 31] = lines[slot];
			filter[z + 62] = lines[slot + 1 + 18 * 16];
			filter[z + 63] = lines[slot + 1];
			MiddleSamples( filter, z - HistorySlots * Subbands + 30, to );
			MiddleSamples( filter, z - HistorySlots * Subbands + 62, to[Subbands..] );

			for ( int i = 14, w = 0; i >= 0; i--, w += 16 )
			{
				filter[z + 2 * i] = lines[slot + 18 * (31 - i)];
				filter[z + 2 * i + 1] = lines[slot + 1 + 18 * (31 - i)];
				filter[z + 2 * i + 32] = lines[slot + 1 + 18 * (1 + i)];
				filter[z + 2 * i - 31] = lines[slot + 18 * (1 + i)];

				for ( int half = 0; half < 2; half++ )
				{
					float a = 0, b = 0;
					for ( int k = 0; k < 8; k++ )
					{
						float w0 = Window[w + 2 * k], w1 = Window[w + 2 * k + 1];
						float near = filter[z + 2 * i + half - k * 32], far = filter[z + 2 * i + half - (15 - k) * 32];
						b += near * w1 + far * w0;
						a += k % 2 == 0 ? near * w0 - far * w1 : far * w1 - near * w0;
					}
					to[half * Subbands + 15 - i] = ToSample( a );
					to[half * Subbands + 17 + i] = ToSample( b );
				}
			}
		}

		Array.Copy( filter, SubbandLines * Subbands, filter, 0, HistorySlots * Subbands );
	}

	// A slot's first and seventeenth samples, which the window's symmetry leaves out of the rest.
	static void MiddleSamples( float[] f, int z, Span<short> to )
	{
		to[0] = ToSample( (f[z + 14 * 32] - f[z]) * 29 + (f[z + 32] + f[z + 13 * 32]) * 213
			+ (f[z + 12 * 32] - f[z + 2 * 32]) * 459 + (f[z + 3 * 32] + f[z + 11 * 32]) * 2037
			+ (f[z + 10 * 32] - f[z + 4 * 32]) * 5153 + (f[z + 5 * 32] + f[z + 9 * 32]) * 6574
			+ (f[z + 8 * 32] - f[z + 6 * 32]) * 37489 + f[z + 7 * 32] * 75038 );
		z++;
		to[16] = ToSample( f[z + 14 * 32] * 104 + f[z + 12 * 32] * 1567 + f[z + 10 * 32] * 9727 + f[z + 8 * 32] * 64019
			- f[z + 6 * 32] * 9975 - f[z + 4 * 32] * 45 + f[z + 2 * 32] * 146 - f[z] * 5 );
	}

	static short ToSample( float value ) => (short)Math.Clamp( MathF.Round( value ), short.MinValue, short.MaxValue );

	// A 32 point cosine transform of a slot, in place.
	static void SlotCosine( float[] y, int at )
	{
		Span<float> t = stackalloc float[32];
		for ( int i = 0; i < 8; i++ )
		{
			float x0 = y[at + i * 18], x1 = y[at + (15 - i) * 18], x2 = y[at + (16 + i) * 18], x3 = y[at + (31 - i) * 18];
			float t0 = x0 + x3, t1 = x1 + x2;
			float t2 = (x1 - x2) * Secants[3 * i], t3 = (x0 - x3) * Secants[3 * i + 1];
			t[i] = t0 + t1;
			t[i + 8] = (t0 - t1) * Secants[3 * i + 2];
			t[i + 16] = t3 + t2;
			t[i + 24] = (t3 - t2) * Secants[3 * i + 2];
		}

		for ( int i = 0; i < 32; i += 8 )
		{
			float x0 = t[i], x1 = t[i + 1], x2 = t[i + 2], x3 = t[i + 3], x4 = t[i + 4], x5 = t[i + 5], x6 = t[i + 6], x7 = t[i + 7];
			float rest = x0 - x7;
			x0 += x7;
			x7 = x1 - x6;
			x1 += x6;
			x6 = x2 - x5;
			x2 += x5;
			x5 = x3 - x4;
			x3 += x4;
			x4 = x0 - x3;
			x0 += x3;
			x3 = x1 - x2;
			x1 += x2;
			t[i] = x0 + x1;
			t[i + 4] = (x0 - x1) * 0.70710677f;
			x5 += x6;
			x6 = (x6 + x7) * 0.70710677f;
			x7 += rest;
			x3 = (x3 + x4) * 0.70710677f;
			x5 -= x7 * 0.198912367f;
			x7 += x5 * 0.382683432f;
			x5 -= x7 * 0.198912367f;
			x0 = rest - x6;
			rest += x6;
			t[i + 1] = (rest + x7) * 0.50979561f;
			t[i + 2] = (x4 + x3) * 0.54119611f;
			t[i + 3] = (x0 - x5) * 0.60134488f;
			t[i + 5] = (x0 + x5) * 0.89997619f;
			t[i + 6] = (x4 - x3) * 1.30656302f;
			t[i + 7] = (rest - x7) * 2.56291556f;
		}

		for ( int i = 0; i < 8; i++, at += 4 * 18 )
		{
			float next = i < 7 ? t[25 + i] : 0;
			y[at] = t[i];
			y[at + 18] = t[16 + i] + t[24 + i] + next;
			y[at + 2 * 18] = t[8 + i] + (i < 7 ? t[9 + i] : 0);
			y[at + 3 * 18] = (i < 7 ? t[17 + i] : 0) + t[24 + i] + next;
		}
	}
}
