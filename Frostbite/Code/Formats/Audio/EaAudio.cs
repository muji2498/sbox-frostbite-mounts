using System;
using System.Collections.Generic;

namespace Frostbite.Audio;

public sealed class PcmAudio
{
	public short[] Samples;
	public int Channels;
	public int SampleRate;

	public int Frames => Channels > 0 ? Samples.Length / Channels : 0;
	public float Seconds => SampleRate > 0 ? (float)Frames / SampleRate : 0;

	public float[] Mono()
	{
		var mono = new float[Frames];
		for ( int f = 0; f < mono.Length; f++ )
		{
			float sum = 0;
			for ( int c = 0; c < Channels; c++ ) sum += Samples[f * Channels + c];
			mono[f] = sum / (Channels * 32768f);
		}
		return mono;
	}
}

/// <summary>
/// EA's block-based SNR/SNS sound streams.
/// </summary>
public static class EaAudio
{
	public const int CodecPcm16 = 2;
	public const int CodecXas = 4;
	public const int CodecLayer3 = 6;
	public const int CodecSpeex = 9;

	// PCM blocks hold 128 samples a frame, the channels' frames in turn.
	public static PcmAudio Decode( byte[] data, int offset )
	{
		if ( data is null || offset < 0 || offset + 12 > data.Length || data[offset] != 0x48 ) return null;

		int headerSize = U24( data, offset + 1 );
		uint info = U32( data, offset + 4 );
		int codec = (int)((info >> 24) & 0x0F);
		int channels = (int)((info >> 18) & 0x3F) + 1;
		int rate = (int)(info & 0x3FFFF);
		int total = (int)(U32( data, offset + 8 ) & 0x3FFFFFFF);
		if ( codec is not (CodecPcm16 or CodecXas or CodecLayer3 or CodecSpeex) || rate <= 0 ) return null;

		// Frames are whole, so the last one can end past the sound.
		var samples = new List<short>( (total + SpeexDecoder.FrameSamples) * channels );
		var layer3 = codec == CodecLayer3 ? new EaLayer3( channels ) : null;
		var speex = codec == CodecSpeex ? new EaSpeex( channels ) : null;
		int pos = offset + Math.Max( headerSize, 12 );
		while ( pos + 8 <= data.Length && samples.Count < total * channels )
		{
			byte type = data[pos];
			int size = U24( data, pos + 1 );
			if ( type == 0x45 || size < 8 ) break; // 'E'
			if ( type == 0x44 && layer3 is not null )
			{
				if ( !layer3.Read( data, pos + 8, Math.Min( pos + size, data.Length ), samples ) ) break;
			}
			else if ( type == 0x44 && speex is not null )
			{
				if ( !speex.Read( data, pos + 8, Math.Min( pos + size, data.Length ), samples ) ) break;
			}
			else if ( type == 0x44 && codec == CodecXas )
			{
				int count = (int)U32( data, pos + 4 ), at = pos + 8, end = pos + size;
				var frame = new short[128];
				for ( int done = 0; done < count && samples.Count < total * channels; done += 128 )
				{
					int start = samples.Count, take = Math.Min( 128, count - done );
					for ( int i = 0; i < take * channels; i++ ) samples.Add( 0 );
					for ( int c = 0; c < channels; c++, at += XasFrameSize )
					{
						if ( at + XasFrameSize > end ) break;
						XasFrame( data, at, frame );
						for ( int i = 0; i < take; i++ ) samples[start + i * channels + c] = frame[i];
					}
				}
			}
			else if ( type == 0x44 )               // 'D'
			{
				// EA-XAS predictors, in 256ths: next = (a * last + b * before) / 256.
				int count = Math.Min( (int)U32( data, pos + 4 ), (size - 8) / (2 * channels) );
				for ( int s = 0; s < count; s++ )
					for ( int c = 0; c < channels; c++ )
					{
						int p = pos + 8 + (c * count + s) * 2;
						samples.Add( p + 1 < data.Length ? (short)((data[p] << 8) | data[p + 1]) : (short)0 );
					}
			}
			pos += size;
		}

		if ( samples.Count > total * channels ) samples.RemoveRange( total * channels, samples.Count - total * channels );
		return new PcmAudio { Samples = samples.ToArray(), Channels = channels, SampleRate = rate };
	}

	const int XasFrameSize = 76;

	// An EA-XAS frame is 128 samples in 76 bytes: four runs of 32, each with a u32 header of its first two samples, predictor and shift.
	static readonly int[,] XasPredictors = { { 0, 0 }, { 240, 0 }, { 460, -208 }, { 392, -220 } };

	static void XasFrame( byte[] d, int at, short[] output )
	{
		for ( int run = 0; run < 4; run++ )
		{
			uint header = (uint)(d[at + run * 4] | d[at + run * 4 + 1] << 8 | d[at + run * 4 + 2] << 16 | d[at + run * 4 + 3] << 24);
			int before = (short)(header & 0xFFF0), last = (short)((header >> 16) & 0xFFF0);
			int predictor = (int)(header & 3), shift = (int)((header >> 16) & 0x0F);
			int a = XasPredictors[predictor, 0], b = XasPredictors[predictor, 1];
			output[run * 32] = (short)before;
			output[run * 32 + 1] = (short)last;
			for ( int j = 0; j < 15; j++ )
			{
				int packed = d[at + 16 + j * 4 + run];
				for ( int k = 0; k < 2; k++ )
				{
					int residual = (k == 0 ? packed >> 4 : packed) & 0x0F;
					if ( residual >= 8 ) residual -= 16;
					int sample = Math.Clamp( ((residual << 12) >> shift) + ((a * last + b * before + 128) >> 8), short.MinValue, short.MaxValue );
					output[run * 32 + 2 + j * 2 + k] = (short)sample;
					before = last;
					last = sample;
				}
			}
		}
	}

	static int U24( byte[] d, int p ) => (d[p] << 16) | (d[p + 1] << 8) | d[p + 2];
	static uint U32( byte[] d, int p ) => (uint)((d[p] << 24) | (d[p + 1] << 16) | (d[p + 2] << 8) | d[p + 3]);
}
