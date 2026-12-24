using System;
using System.Collections.Generic;

namespace Frostbite.Audio;

/// <summary>
/// EA's EALayer3 sound: MPEG Layer III granules, each in a small frame of its own rather than an MP3's. A frame can carry the
/// plain samples of its granule too, so that a sound's start plays without waiting for the granules before it. Sounds of more
/// than two channels take turns in ones and twos. The frame layout follows vgmstream.
/// </summary>
sealed class EaLayer3
{
	const int Mpeg2 = 2, Mpeg1 = 3, JointStereo = 1, Mono = 3;

	sealed class Stream
	{
		public int First, Channels;
		public LayerThree Decoder;
		public readonly short[] Samples = new short[2 * LayerThree.GranuleSamples];
	}

	readonly List<Stream> _streams = new();
	readonly int _channels;

	public EaLayer3( int channels )
	{
		_channels = channels;
		for ( int c = 0; c < channels; c += 2 ) _streams.Add( new Stream { First = c, Channels = Math.Min( 2, channels - c ) } );
	}

	/// <summary>
	/// Decodes a block's frames, which it holds whole. False when one can't be read.
	/// </summary>
	public bool Read( byte[] data, int at, int end, List<short> samples )
	{
		while ( at < end )
		{
			int start = samples.Count;
			for ( int i = 0; i < _channels * LayerThree.GranuleSamples; i++ ) samples.Add( 0 );
			foreach ( var stream in _streams )
			{
				int size = ReadFrame( stream, data, at, end );
				if ( size == 0 )
				{
					samples.RemoveRange( start, samples.Count - start );
					return false;
				}
				for ( int c = 0; c < stream.Channels; c++ )
					for ( int i = 0; i < LayerThree.GranuleSamples; i++ )
						samples[start + i * _channels + stream.First + c] = stream.Samples[c * LayerThree.GranuleSamples + i];
				at += size;
			}
		}
		return true;
	}

	// A u16 of a frame's size with a flag on top; with it, a u32 of how to join plain samples, their count and the granule's size.
	// Then the granule, and the plain samples.
	static int ReadFrame( Stream stream, byte[] data, int at, int end )
	{
		if ( at + 6 > end ) return 0;
		int size = (data[at] & 0x0F) << 8 | data[at + 1];
		bool hasPlain = (data[at] & 0x80) != 0;
		if ( size < 6 || at + size > end ) return 0;

		int granule = at + 2, plain = 0;
		if ( hasPlain )
		{
			plain = (data[at + 3] & 0x0F) << 6 | data[at + 4] >> 2;
			granule += 4;
		}
		int plainAt = at + size - plain * stream.Channels * 2;
		if ( plain > LayerThree.GranuleSamples || plainAt < granule ) return 0;

		if ( !ReadGranule( stream, data, granule, plainAt ) ) return 0;

		// The granule is decoded even so, for the next one to build on.
		for ( int i = 0; i < plain; i++ )
			for ( int c = 0; c < stream.Channels; c++, plainAt += 2 )
				stream.Samples[c * LayerThree.GranuleSamples + i] = (short)(data[plainAt] << 8 | data[plainAt + 1]);
		return size;
	}

	// The end of an MP3 frame's header, whether the granule is a frame's second, and what a second keeps of the first's scales.
	static bool ReadGranule( Stream stream, byte[] data, int at, int end )
	{
		if ( at + 2 > end ) return false;
		int header = data[at], version = header >> 6, rate = header >> 4 & 3, mode = header >> 2 & 3, stereo = header & 3;
		if ( version < Mpeg2 || rate == 3 || (mode == Mono ? 1 : 2) != stream.Channels ) return false;
		if ( mode == JointStereo && (stereo & 1) != 0 ) return false;

		int bit = at * 8 + 9;
		bool isSecond = (data[at + 1] & 0x80) != 0;
		var reuse = new int[stream.Channels];
		if ( isSecond && version == Mpeg1 )
			for ( int c = 0; c < reuse.Length; c++, bit += 4 )
				reuse[c] = (data[bit >> 3] << 8 | data[(bit >> 3) + 1]) >> (12 - (bit & 7)) & 15;
		if ( bit + (version == Mpeg1 ? 59 : 63) * stream.Channels > end * 8 ) return false;

		stream.Decoder ??= new LayerThree( stream.Channels, version == Mpeg1 ? rate : 3 + rate );
		return stream.Decoder.Decode( data, bit, end, reuse, mode == JointStereo && stereo == 2, stream.Samples );
	}
}
