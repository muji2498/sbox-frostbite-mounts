using System;

namespace Frostbite.Audio;

/// <summary>
/// Decodes Speex speech in its ultra-wideband mode, 640 samples at 32 kHz a frame. The sound is split into a low and a high half
/// twice over: the lowest quarter is modelled as a voice, and each band above it as the band below's excitation or a coded one,
/// shaped by a filter. Frames are decoded in order. Adapted from the Speex reference decoder.
/// </summary>
sealed partial class SpeexDecoder
{
	public const int FrameSamples = 640;

	const int Subframes = 4;

	readonly LowBand _voice = new();
	readonly HighBand _wide = new( 160, 0.9f ), _ultra = new( 320, 0.7f );

	/// <summary>
	/// Decodes a frame. False when its mode isn't one Speex has.
	/// </summary>
	public bool Decode( byte[] data, int at, int size, short[] output )
	{
		var bits = new Bits( data, at, size );
		if ( !_voice.Decode( ref bits ) ) return false;
		if ( !_wide.Decode( ref bits, _voice, _voice.IsSilent ) ) return false;
		if ( !_ultra.Decode( ref bits, _wide, _voice.IsSilent ) ) return false;

		for ( int i = 0; i < FrameSamples; i++ )
			output[i] = (short)Math.Clamp( MathF.Floor( _ultra.Output[i] + 0.5f ), short.MinValue, short.MaxValue );
		return true;
	}

	struct Bits
	{
		readonly byte[] _data;
		readonly int _end;
		int _at;

		public Bits( byte[] data, int at, int size )
		{
			_data = data;
			_at = at * 8;
			_end = (at + size) * 8;
		}

		public readonly int Left => _end - _at;

		// Bits past the end are 0.
		public int Read( int count )
		{
			int value = 0;
			for ( ; count > 0; count--, _at++ )
				value = value << 1 | (Left > 0 ? _data[_at >> 3] >> (7 - (_at & 7)) & 1 : 0);
			return value;
		}
	}

	/// <summary>
	/// A decoded band, and what the band above it is built from.
	/// </summary>
	abstract class Band
	{
		public readonly float[] Output, Excitation;

		// For each part of the frame, how loud the band's excitation is, and its filter's response at the band's upper edge.
		public readonly float[] Level = new float[Subframes], EdgeResponse = new float[Subframes];

		// The filter's lines and coefficients last used, and what it carries over.
		protected readonly float[] LastLines, Filter, FilterMemory;
		protected bool IsFirst = true;

		uint _seed = 1000;

		protected Band( int samples, int order )
		{
			Output = new float[samples];
			Excitation = new float[samples];
			LastLines = new float[order];
			Filter = new float[order];
			FilterMemory = new float[order];
		}

		// Evenly spread noise, the same in every decoder.
		protected float Noise( float level )
		{
			_seed = 1664525 * _seed + 1013904223;
			float even = BitConverter.Int32BitsToSingle( (int)(0x3F800000 | _seed & 0x007FFFFF) ) - 1.5f;
			return 3.4642f * level * even;
		}

		// Adds a run of codebook vectors, each with a sign in front if the codebook has them.
		protected static void AddShapes( ref Bits bits, Shapes shapes, Span<float> to, float scale )
		{
			for ( int i = 0; i < shapes.Count; i++ )
			{
				float gain = shapes.Signed && bits.Read( 1 ) != 0 ? -scale : scale;
				int at = bits.Read( shapes.Bits ) * shapes.Size;
				for ( int j = 0; j < shapes.Size; j++ ) to[i * shapes.Size + j] += gain * 0.03125f * shapes.Codebook[at + j];
			}
		}

		// Runs a signal through an all-pole filter in place.
		protected void Shape( Span<float> signal, ReadOnlySpan<float> filter )
		{
			var memory = FilterMemory;
			int last = memory.Length - 1;
			for ( int i = 0; i < signal.Length; i++ )
			{
				float y = signal[i] + memory[0];
				for ( int j = 0; j < last; j++ ) memory[j] = memory[j + 1] - filter[j] * y;
				memory[last] = -filter[last] * y;
				signal[i] = y;
			}
		}

		// The filter for a part of the frame, its lines on their way from the last frame's to this one's and kept a margin apart.
		protected void MakeFilter( ReadOnlySpan<float> lines, int part, float margin, Span<float> filter )
		{
			int order = lines.Length;
			Span<float> at = stackalloc float[order];
			float t = (1f + part) / Subframes;
			for ( int i = 0; i < order; i++ ) at[i] = (1 - t) * LastLines[i] + t * lines[i];
			at[0] = Math.Max( at[0], margin );
			at[order - 1] = Math.Min( at[order - 1], MathF.PI - margin );
			for ( int i = 1; i < order - 1; i++ )
			{
				at[i] = Math.Max( at[i], at[i - 1] + margin );
				if ( at[i] > at[i + 1] - margin ) at[i] = 0.5f * (at[i] + at[i + 1] - margin);
			}
			LinesToFilter( at, filter );
		}

		// Multiplies out the two polynomials whose roots the lines are, the even lines' and the odd lines', and averages them.
		static void LinesToFilter( Span<float> lines, Span<float> filter )
		{
			int order = lines.Length;
			Span<float> memory = stackalloc float[2 * order + 2];
			memory.Clear();
			for ( int i = 0; i < order; i++ ) lines[i] = 2 * MathF.Cos( lines[i] );

			float even = 1, odd = 1;
			for ( int j = 0; j <= order; j++ )
			{
				for ( int i = 0; i < order; i += 2 )
				{
					var m = memory.Slice( 2 * i, 4 );
					float nextEven = even - lines[i] * m[0] + m[1], nextOdd = odd - lines[i + 1] * m[2] + m[3];
					(m[1], m[3], m[0], m[2]) = (m[0], m[2], even, odd);
					(even, odd) = (nextEven, nextOdd);
				}
				if ( j > 0 ) filter[j - 1] = 0.5f * (even + memory[2 * order] + (odd - memory[2 * order + 1]));
				(memory[2 * order], memory[2 * order + 1]) = (even, odd);
				even = odd = 0;
			}
		}

		protected static float Loudness( ReadOnlySpan<float> signal )
		{
			float sum = 0;
			foreach ( float x in signal ) sum += x * x;
			return MathF.Sqrt( 0.1f + sum / signal.Length );
		}
	}

	/// <summary>
	/// A codebook, and how many of its vectors make up a part of a frame.
	/// </summary>
	sealed record Shapes( sbyte[] Codebook, int Size, int Count, int Bits, bool Signed = false );
}
