using System;

namespace Frostbite.Audio;

sealed partial class SpeexDecoder
{
	/// <summary>
	/// A band as wide as the one below it, joined to it: Output has twice the band below's samples.
	/// </summary>
	sealed class HighBand : Band
	{
		const int Order = 8, ModeBits = 3, History = 32;

		readonly int _samples, _partSamples;
		readonly float _folding;
		readonly float[] _own, _coded, _late, _low, _high;
		float _level;

		/// <param name="folding">How much of the band below's excitation is reused when none is coded.</param>
		public HighBand( int samples, float folding ) : base( 2 * samples, Order )
		{
			_samples = samples;
			_partSamples = samples / Subframes;
			_folding = folding;
			_own = new float[samples];
			_coded = new float[_partSamples];
			_late = new float[_partSamples];
			_low = new float[History + samples];
			_high = new float[History + samples];
		}

		static readonly Shapes Shapes8x128 = new( SpeexCodebooks.BandShapes8x128, 8, 5, 7, Signed: true );

		// By mode: nothing, the band below's excitation, and three qualities of a coded one, the last of two codebooks added up.
		static readonly Shapes[] Modes = { null, null, new( SpeexCodebooks.BandShapes10x32, 10, 4, 5 ), Shapes8x128, Shapes8x128 };

		static readonly float[] Gains =
		{
			0.97979f, 1.28384f, 1.68223f, 2.20426f, 2.88829f, 3.78458f, 4.95900f, 6.49787f,
			8.51428f, 11.15642f, 14.61846f, 19.15484f, 25.09895f, 32.88761f, 43.09325f, 56.46588f,
		};

		public bool Decode( ref Bits bits, Band below, bool isSilent )
		{
			int mode = bits.Left > 0 && bits.Read( 1 ) != 0 ? bits.Read( ModeBits ) : 0;
			if ( mode >= Modes.Length ) return false;
			// The codebooks cover a part of 40 samples.
			if ( mode > 1 && _partSamples != 40 ) return false;

			if ( mode == 0 ) DecodeNothing( isSilent );
			else DecodeBand( ref bits, mode, below );
			Join( below.Output );
			return true;
		}

		// Silence keeps the noise it had, and otherwise the filter rings out.
		void DecodeNothing( bool isSilent )
		{
			for ( int i = 0; i < _samples; i++ ) _own[i] = isSilent ? Noise( _level ) : 0;
			Shape( _own, Filter );
			Array.Clear( Excitation, 0, Excitation.Length );
			IsFirst = true;
		}

		void DecodeBand( ref Bits bits, int mode, Band below )
		{
			Span<float> lines = stackalloc float[Order], filter = stackalloc float[Order];
			for ( int i = 0; i < Order; i++ ) lines[i] = 0.3125f * i + 0.75f;
			AddLines( ref bits, SpeexCodebooks.BandLines, lines, 0.0039062f );
			AddLines( ref bits, SpeexCodebooks.BandLinesFine, lines, 0.0019531f );
			if ( IsFirst ) lines.CopyTo( LastLines );

			float power = 0;
			for ( int part = 0; part < Subframes; part++ )
			{
				MakeFilter( lines, part, 0.05f, filter );

				// Where the bands meet, the high one's filter has to go on from the low one's.
				float lower = 1, upper = 1;
				for ( int i = 0; i < Order; i += 2 )
				{
					lower += filter[i + 1] - filter[i];
					upper += filter[i] + filter[i + 1];
				}
				EdgeResponse[part] = upper;
				float ratio = Math.Max( (below.EdgeResponse[part] + 0.01f) / (lower + 0.01f), 1e-15f );

				int at = part * _partSamples;
				Array.Clear( _coded, 0, _partSamples );
				if ( Modes[mode] is not { } shapes )
				{
					float gain = _folding * MathF.Exp( 0.125f * (bits.Read( 5 ) - 10) ) / ratio;
					for ( int i = 0; i < _partSamples; i += 2 )
					{
						_coded[i] = gain * below.Excitation[at + i];
						_coded[i + 1] = -gain * below.Excitation[at + i + 1];
					}
				}
				else
				{
					float gain = 0.87360f * Gains[bits.Read( 4 )] * below.Level[part] / ratio;
					AddShapes( ref bits, shapes, _coded, gain );
					if ( mode == 4 ) AddShapes( ref bits, shapes, _coded, 0.4f * gain );
				}

				for ( int i = 0; i < _partSamples; i++ )
				{
					Excitation[2 * (at + i)] = _coded[i];
					Excitation[2 * (at + i) + 1] = 0;
				}

				// Heard a part late, as the band below is.
				Array.Copy( _late, 0, _own, at, _partSamples );
				Shape( _own.AsSpan( at, _partSamples ), Filter );
				Array.Copy( _coded, _late, _partSamples );
				filter.CopyTo( Filter );

				Level[part] = Loudness( _late );
				power += Level[part] * Level[part] / Subframes;
			}
			_level = MathF.Sqrt( power );
			lines.CopyTo( LastLines );
			IsFirst = false;
		}

		// Puts the two bands back together through a pair of mirrored filters.
		void Join( float[] below )
		{
			Array.Copy( below, 0, _low, History, _samples );
			Array.Copy( _own, 0, _high, History, _samples );
			for ( int n = 0; n < _samples; n++ )
			{
				float even = 0, odd = 0;
				for ( int j = 0; j < History; j++ )
				{
					float low = _low[History + n - j], high = _high[History + n - j];
					even += Mirror[2 * j] * (low - high);
					odd += Mirror[2 * j + 1] * (low + high);
				}
				Output[2 * n] = 2 * even;
				Output[2 * n + 1] = 2 * odd;
			}
			Array.Copy( _low, _samples, _low, 0, History );
			Array.Copy( _high, _samples, _high, 0, History );
		}

		static readonly float[] Mirror = MakeMirror();

		// The filter reads the same both ways.
		static float[] MakeMirror()
		{
			float[] half =
			{
				3.596189e-05f, -0.0001123515f, -0.0001104587f, 0.0002790277f, 0.0002298438f, -0.0005953563f, -0.0003823631f, 0.00113826f,
				0.0005308539f, -0.001986177f, -0.0006243724f, 0.003235877f, 0.0005743159f, -0.004989147f, -0.0002584767f, 0.007367171f,
				-0.0004857935f, -0.01050689f, 0.001894714f, 0.01459396f, -0.004313674f, -0.01994365f, 0.00828756f, 0.02716055f,
				-0.01485397f, -0.03764973f, 0.026447f, 0.05543245f, -0.05095487f, -0.09779096f, 0.1382363f, 0.4600981f,
			};
			var whole = new float[2 * half.Length];
			for ( int i = 0; i < half.Length; i++ ) whole[i] = whole[^(i + 1)] = half[i];
			return whole;
		}
	}
}
