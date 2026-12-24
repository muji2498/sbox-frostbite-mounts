using System.Collections.Generic;

namespace Frostbite.Audio;

/// <summary>
/// EA's Speex sound: Speex frames behind a byte of their size, the channels' in turn, each channel decoded by itself.
/// </summary>
sealed class EaSpeex
{
	// Samples the encoder put in front of the sound.
	const int Delay = 509;

	readonly SpeexDecoder[] _decoders;
	readonly short[] _frame = new short[SpeexDecoder.FrameSamples];
	int _skip = Delay;

	public EaSpeex( int channels )
	{
		_decoders = new SpeexDecoder[channels];
		for ( int c = 0; c < channels; c++ ) _decoders[c] = new SpeexDecoder();
	}

	/// <summary>
	/// Decodes a block's frames, which it holds whole. False when one can't be read.
	/// </summary>
	public bool Read( byte[] data, int at, int end, List<short> samples )
	{
		int channels = _decoders.Length;
		while ( at < end )
		{
			int start = samples.Count, count = SpeexDecoder.FrameSamples - _skip;
			for ( int i = 0; i < count * channels; i++ ) samples.Add( 0 );
			for ( int c = 0; c < channels; c++ )
			{
				int size = at < end ? data[at++] : 0;
				if ( size == 0 || at + size > end || !_decoders[c].Decode( data, at, size, _frame ) )
				{
					samples.RemoveRange( start, samples.Count - start );
					return false;
				}
				for ( int i = 0; i < count; i++ ) samples[start + i * channels + c] = _frame[_skip + i];
				at += size;
			}
			_skip = 0;
		}
		return true;
	}
}
