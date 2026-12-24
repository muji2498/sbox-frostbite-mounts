using System;

namespace Frostbite.Audio;

sealed partial class SpeexDecoder
{
	/// <summary>
	/// The voice below 4 kHz: an excitation that repeats itself a pitch period ago with a coded difference, through a filter of ten lines.
	/// </summary>
	sealed class LowBand : Band
	{
		const int Samples = 160, PartSamples = Samples / Subframes, Order = 10;
		const int MinPitch = 17, MaxPitch = 144, CombPitch = 40;

		// The excitation of this frame and what a pitch period can reach before it.
		const int Start = 2 * MaxPitch + PartSamples + 6;
		readonly float[] _excitation = new float[Start + Samples + 6];

		readonly float[] _highPass = new float[2];
		int _pulseAt;
		float _lastPulse, _lastNoise, _mean;

		/// <summary>
		/// Whether the encoder found nothing but background noise, and may send frames without content.
		/// </summary>
		public bool IsSilent { get; private set; }

		public LowBand() : base( Samples, Order ) { }

		enum Pitch
		{
			// One period and strength for the frame, or one period with coded gains, or a period for each part.
			Steady, PerFrame, PerPart
		}

		/// <param name="GainBits">Bits of each part's loudness next to the frame's.</param>
		/// <param name="Comb">How much the pitch is brought out afterwards.</param>
		sealed record Mode( Pitch Pitch, int GainBits, Shapes Shapes, float Comb, bool Fine = false, bool Twice = false );

		static readonly Shapes Shapes5x64 = new( SpeexCodebooks.Shapes5x64, 5, 8, 6 );

		static readonly Mode[] Modes =
		{
			null,
			new( Pitch.Steady, 0, null, 0 ),
			new( Pitch.PerFrame, 0, new( SpeexCodebooks.Shapes10x16, 10, 4, 4 ), 0.6f ),
			new( Pitch.PerPart, 1, new( SpeexCodebooks.Shapes10x32, 10, 4, 5 ), 0.55f ),
			new( Pitch.PerPart, 1, new( SpeexCodebooks.Shapes8x128, 8, 5, 7 ), 0.45f ),
			new( Pitch.PerPart, 3, Shapes5x64, 0.25f, Fine: true ),
			new( Pitch.PerPart, 3, new( SpeexCodebooks.Shapes5x256, 5, 8, 8 ), 0.15f, Fine: true ),
			new( Pitch.PerPart, 3, Shapes5x64, 0.05f, Fine: true, Twice: true ),
			new( Pitch.Steady, 0, new( SpeexCodebooks.Shapes20x32, 20, 2, 5 ), 0.5f ),
		};

		static readonly float[] FineGains = { 0.061130f, 0.163546f, 0.310413f, 0.428220f, 0.555887f, 0.719055f, 0.938694f, 1.326874f };
		static readonly float[] CoarseGains = { 0.70469f, 1.05127f };

		public bool Decode( ref Bits bits )
		{
			if ( bits.Left < 5 || bits.Read( 1 ) != 0 ) return false;
			int number = bits.Read( 4 );
			if ( number >= Modes.Length ) return false;

			Array.Copy( _excitation, Samples, _excitation, 0, _excitation.Length - Samples );
			if ( Modes[number] is not { } mode )
			{
				DecodeNothing();
				return true;
			}

			Span<float> lines = stackalloc float[Order];
			ReadLines( ref bits, mode.Fine, lines );
			if ( IsFirst ) lines.CopyTo( LastLines );

			int framePitch = mode.Pitch == Pitch.PerPart ? 0 : MinPitch + bits.Read( 7 );
			float strength = mode.Pitch == Pitch.Steady ? 0.066667f * bits.Read( 4 ) : 0;
			float gain = MathF.Exp( bits.Read( 5 ) / 3.5f );
			IsSilent = mode.Shapes is null && bits.Read( 4 ) == 15;

			int bestPitch = CombPitch;
			float bestStrength = 0;
			for ( int part = 0; part < Subframes; part++ )
			{
				var excitation = _excitation.AsSpan( Start + part * PartSamples, PartSamples );
				var added = Excitation.AsSpan( part * PartSamples, PartSamples );
				excitation.Clear();
				added.Clear();

				var (pitch, partStrength) = mode.Pitch == Pitch.Steady
					? Repeat( part, framePitch, Math.Min( strength, 0.99f ) )
					: ReadRepeat( ref bits, mode, part, framePitch, excitation );
				Prefer( pitch, partStrength, ref bestPitch, ref bestStrength );

				float partGain = mode.GainBits switch { 3 => gain * FineGains[bits.Read( 3 )], 1 => gain * CoarseGains[bits.Read( 1 )], _ => gain };
				if ( mode.Shapes is null )
				{
					for ( int i = 0; i < PartSamples; i++ ) added[i] = partGain * Noise( 1 );
					Pulse( excitation, added, framePitch, strength, gain );
				}
				else
				{
					AddShapes( ref bits, mode.Shapes, added, partGain );
					if ( mode.Twice ) AddShapes( ref bits, mode.Shapes, added, 0.454545f * partGain );
					for ( int i = 0; i < PartSamples; i++ ) excitation[i] += added[i];
				}
				Level[part] = Loudness( excitation );
			}

			// What is heard trails the excitation by a part, for the comb filter to look ahead.
			if ( mode.Comb > 0 )
			{
				Comb( Start - PartSamples, Output.AsSpan( 0, 2 * PartSamples ), bestPitch, mode.Comb );
				Comb( Start + PartSamples, Output.AsSpan( 2 * PartSamples ), bestPitch, mode.Comb );
			}
			else Array.Copy( _excitation, Start - PartSamples, Output, 0, Samples );

			Span<float> filter = stackalloc float[Order];
			for ( int part = 0; part < Subframes; part++ )
			{
				MakeFilter( lines, part, 0.002f, filter );
				float edge = 1;
				for ( int i = 0; i < Order; i += 2 ) edge += filter[i + 1] - filter[i];
				EdgeResponse[part] = edge;

				Shape( Output.AsSpan( part * PartSamples, PartSamples ), Filter );
				filter.CopyTo( Filter );
			}
			HighPass();

			lines.CopyTo( LastLines );
			IsFirst = false;
			return true;
		}

		// A frame without content goes on as noise as loud as the last one, its filter softened.
		void DecodeNothing()
		{
			Span<float> filter = stackalloc float[Order];
			float soften = 1;
			for ( int i = 0; i < Order; i++ ) filter[i] = (soften *= 0.93f) * Filter[i];

			var excitation = _excitation.AsSpan( Start, Samples );
			float level = Loudness( excitation );
			for ( int i = 0; i < Samples; i++ ) excitation[i] = Noise( level );
			for ( int part = 0; part < Subframes; part++ ) Level[part] = Loudness( excitation.Slice( part * PartSamples, PartSamples ) );
			Array.Clear( Excitation, 0, Samples );

			excitation.CopyTo( Output );
			Shape( Output, filter );
			IsFirst = true;
		}

		static void ReadLines( ref Bits bits, bool fine, Span<float> lines )
		{
			for ( int i = 0; i < Order; i++ ) lines[i] = 0.25f * i + 0.25f;
			AddLines( ref bits, SpeexCodebooks.Lines, lines, 0.0039062f );
			AddLines( ref bits, SpeexCodebooks.LowLines, lines[..5], 0.0019531f );
			if ( fine ) AddLines( ref bits, SpeexCodebooks.LowLinesFine, lines[..5], 0.00097656f );
			AddLines( ref bits, SpeexCodebooks.HighLines, lines[5..], 0.0019531f );
			if ( fine ) AddLines( ref bits, SpeexCodebooks.HighLinesFine, lines[5..], 0.00097656f );
		}

		(int Pitch, float Strength) Repeat( int part, int pitch, float strength )
		{
			int at = Start + part * PartSamples;
			for ( int i = at; i < at + PartSamples; i++ ) _excitation[i] = strength * _excitation[i - pitch];
			return (pitch, strength);
		}

		// Repeats the excitation with a gain for each of the three samples around a period ago. A period shorter than the part is
		// repeated from its start.
		(int Pitch, float Strength) ReadRepeat( ref Bits bits, Mode mode, int part, int framePitch, Span<float> to )
		{
			int pitch = mode.Pitch == Pitch.PerPart ? MinPitch + bits.Read( 7 ) : framePitch;
			var (gains, gainBits) = mode.Fine ? (SpeexCodebooks.PitchGains, 7) : (SpeexCodebooks.PitchGainsCoarse, 5);
			int entry = bits.Read( gainBits ) * 4, start = Start + part * PartSamples;

			float strength = 0;
			for ( int tap = 0; tap < 3; tap++ )
			{
				float gain = 0.015625f * gains[entry + 2 - tap] + 0.5f;
				strength += tap == 1 ? Math.Abs( gain ) : gain > 0 ? gain : -0.5f * gain;

				int ago = pitch + 1 - tap, once = Math.Min( PartSamples, ago ), twice = Math.Min( PartSamples, ago + pitch );
				for ( int i = 0; i < once; i++ ) to[i] += gain * _excitation[start + i - ago];
				for ( int i = once; i < twice; i++ ) to[i] += gain * _excitation[start + i - ago - pitch];
			}
			for ( int i = 0; i < to.Length; i++ ) to[i] = Math.Clamp( to[i], -32000, 32000 );
			return (pitch, strength);
		}

		// The frame's pitch is its strongest part's, a multiple or fraction of the best so far having to beat it by less or more.
		static void Prefer( int pitch, float strength, ref int best, ref float bestStrength )
		{
			bool isFraction = Near( 2 * best - pitch, 3 * best - pitch, 4 * best - pitch );
			bool isMultiple = Near( best - 2 * pitch, best - 3 * pitch, best - 4 * pitch );
			if ( !(strength > bestStrength && !isFraction) && !(strength > 0.6f * bestStrength && isMultiple)
				&& !(0.67f * strength > bestStrength && isFraction) ) return;
			best = pitch;
			bestStrength = Math.Max( strength, bestStrength );
		}

		static bool Near( int twice, int thrice, int fourfold ) => Math.Abs( twice ) < 3 || Math.Abs( thrice ) < 4 || Math.Abs( fourfold ) < 5;

		// The lowest mode has no coded excitation: a pulse each period, over noise that gives way as the voice gets stronger.
		void Pulse( Span<float> excitation, Span<float> noise, int pitch, float strength, float gain )
		{
			float voice = Math.Clamp( 1.5f * (strength - 0.2f), 0, 1 );
			excitation.Clear();
			for ( ; _pulseAt < PartSamples; _pulseAt += pitch )
				if ( _pulseAt >= 0 ) excitation[_pulseAt] = MathF.Sqrt( 2 * pitch ) * voice * gain;
			_pulseAt -= PartSamples;

			for ( int i = 0; i < PartSamples; i++ )
			{
				float pulse = excitation[i];
				float mixed = 0.7f * pulse + 0.3f * _lastPulse + (1 - 0.85f * voice) * noise[i] - 0.15f * voice * _lastNoise;
				_lastPulse = pulse;
				_lastNoise = noise[i];
				_mean = 0.8f * _mean + 0.2f * mixed;
				excitation[i] = mixed - _mean;
			}
		}

		// Brings out the pitch: adds the excitation a period before, and one after or two before, as far as each resembles it.
		void Comb( int start, Span<float> to, int pitch, float amount )
		{
			int length = to.Length;
			Span<float> near = stackalloc float[length], far = stackalloc float[length];
			bool isLong = pitch > CombPitch;
			Align( start, pitch, near );
			Align( start, isLong ? 2 * pitch : -pitch, far );

			var signal = _excitation.AsSpan( start, length );
			float size = MathF.Sqrt( 1 + Dot( signal, signal ) );
			float least = 0.4f * amount + 0.07f, most = 0.5f + 1.72f * (least - 0.07f);
			float nearGain = Gain( signal, near ) * (isLong ? 0.7f : 0.6f), farGain = Gain( signal, far ) * (isLong ? 0.3f : 0.6f);
			for ( int i = 0; i < length; i++ ) to[i] = signal[i] + nearGain * near[i] + farGain * far[i];

			float before = Math.Max( Loudness( signal ), 1 ), after = Math.Max( Loudness( to ), 1 );
			float level = Math.Min( before, after ) / after;
			for ( int i = 0; i < length; i++ ) to[i] *= level;

			float Gain( Span<float> signal, Span<float> other )
			{
				float otherSize = MathF.Sqrt( 1000 + Dot( other, other ) );
				float alike = Math.Clamp( Dot( other, signal ) / (size * otherSize), 0, 1 );
				return least / Math.Max( 1 - most * alike * alike, least ) * size / otherSize;
			}
		}

		// Between samples, by a third of one either way or a half.
		static readonly float[][] Shifts =
		{
			new[] { -0.011915f, 0.046995f, -0.152373f, 0.614108f, 0.614108f, -0.152373f, 0.046995f },
			new[] { -0.0324855f, 0.0859768f, -0.2042986f, 0.9640297f, 0.2086420f, -0.0302054f, -0.0063646f },
			new[] { -0.0063646f, -0.0302054f, 0.2086420f, 0.9640297f, -0.2042986f, 0.0859768f, -0.0324855f },
		};

		// The excitation about a period ago, moved by up to three samples and a fraction to where it matches best.
		void Align( int start, int pitch, Span<float> to )
		{
			var signal = _excitation.AsSpan( start, to.Length );
			Span<float> matches = stackalloc float[7];
			for ( int i = 0; i < 7; i++ ) matches[i] = Dot( signal, _excitation.AsSpan( start - pitch - 3 + i, to.Length ) );

			int shift = -1, move = 0;
			float best = matches[0];
			for ( int s = -1; s < Shifts.Length; s++ )
				for ( int i = 0; i < 7; i++ )
				{
					float match = s < 0 ? matches[i] : 0;
					if ( s >= 0 )
						for ( int k = Math.Max( 3 - i, 0 ); k < Math.Min( 10 - i, 7 ); k++ ) match += Shifts[s][k] * matches[i + k - 3];
					if ( match > best ) (best, shift, move) = (match, s, i);
				}

			int from = start - pitch + move - 3;
			for ( int i = 0; i < to.Length; i++ )
			{
				if ( shift < 0 )
				{
					to[i] = _excitation[from + i];
					continue;
				}
				float sum = 0;
				for ( int k = 0; k < 7; k++ ) sum += _excitation[from + i + k - 3] * Shifts[shift][k];
				to[i] = sum;
			}
		}

		static float Dot( ReadOnlySpan<float> a, ReadOnlySpan<float> b )
		{
			float sum = 0;
			for ( int i = 0; i < a.Length; i++ ) sum += a[i] * b[i];
			return sum;
		}

		void HighPass()
		{
			for ( int i = 0; i < Samples; i++ )
			{
				float x = Output[i], y = 0.98645f * x + _highPass[0];
				_highPass[0] = _highPass[1] - 1.97277f * x + 1.97226f * y;
				_highPass[1] = 0.98645f * x - 0.97332f * y;
				Output[i] = y;
			}
		}
	}

	static void AddLines( ref Bits bits, sbyte[] codebook, Span<float> lines, float scale )
	{
		int at = bits.Read( 6 ) * lines.Length;
		for ( int i = 0; i < lines.Length; i++ ) lines[i] += scale * codebook[at + i];
	}
}
