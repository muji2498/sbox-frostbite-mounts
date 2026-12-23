using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Audio;

namespace FrostbiteMounts;

/// <summary>
/// A level's ambient sound as a sound file.
/// </summary>
sealed class FrostbiteAmbienceLoader( string asset, bool mono, bool loop = true, string on = null ) : ResourceLoader<FrostbiteGameMount>
{
	const float MaxSeconds = 45;

	// Where a sound asset's ambience is mounted, without the mount:// prefix.
	public static string PathOf( string asset, bool mono ) => $"{asset}{(mono ? "_mono" : "")}.vsnd";

	// Where a sound asset is mounted to play once, without the mount:// prefix.
	public static string OncePath( string asset ) => $"{asset}_once.vsnd";

	// Where what a sound asset plays on one of its events ("Open", say) is mounted, without the mount:// prefix.
	public static string EventPath( string asset, string on ) => $"{asset}_on_{on.ToLowerInvariant()}.vsnd";

	public static float GainOf( AssetDatabase db, string asset )
	{
		try { return SoundPatch.Load( db, asset )?.Samplers.FirstOrDefault()?.Gain is > 0.05f and var g ? Math.Clamp( g, 0.3f, 1.5f ) : 1; }
		catch { return 1; }
	}

	protected override object Load()
	{
		var pcm = on is not null ? OnEvent( Host.Database, asset, on ) : (loop ? null : Layers( Host.Database, asset )) ?? Decode( Host.Database, asset );
		if ( pcm is null || pcm.Frames == 0 ) return null;
		pcm = Fold( pcm, mono ? 1 : 2 );
		pcm = Halve( pcm );
		var bytes = new byte[pcm.Samples.Length * 2];
		Buffer.BlockCopy( pcm.Samples, 0, bytes, 0, bytes.Length );
		return SoundFile.FromPcm( Path, bytes, new SoundFile.PcmOptions
		{
			Channels = pcm.Channels,
			Rate = (uint)pcm.SampleRate,
			Bits = 16,
			Loop = loop,
			// A loop region loops the sound whatever Loop says.
			LoopStart = loop ? 0 : -1,
			LoopEnd = loop ? pcm.Frames : 0,
		} );
	}

	static PcmAudio OnEvent( AssetDatabase db, string asset, string on )
	{
		SoundPatch patch;
		try { patch = SoundPatch.Load( db, asset ); }
		catch ( Exception e ) { Log.Trace( $"sound {asset}: {e.Message}" ); return null; }
		uint hash = unchecked( (uint)Frostbite.Levels.LevelReader.FieldHash( on ) );
		foreach ( var sampler in patch?.Samplers.Where( s => s.TriggerParameter == hash ) ?? Enumerable.Empty<SoundPatch.Sampler>() )
		{
			if ( SoundWave.Load( db, sampler.Wave ) is not { Variations.Count: > 0 } wave ) continue;
			if ( wave.Once( Math.Clamp( sampler.Variation, 0, wave.Variations.Count - 1 ) ) is { Frames: > 0 } once )
				return new PcmAudio { Samples = once.Samples, Channels = once.Channels, SampleRate = (int)(once.SampleRate * sampler.Pitch) };
		}
		return null;
	}

	static PcmAudio Decode( AssetDatabase db, string asset )
	{
		if ( db is null ) return null;
		if ( asset.EndsWith( "_wave", StringComparison.OrdinalIgnoreCase ) )
			return SoundWave.Load( db, asset ) is { Variations.Count: > 0 } lone ? lone.Once( 0 ) : null;

		SoundPatch patch;
		try { patch = SoundPatch.Load( db, asset ); }
		catch ( Exception e ) { Log.Trace( $"ambience {asset}: {e.Message}" ); return null; }
		if ( patch is null ) return null;

		// Heard from outside: a vehicle's flyby and exhaust rather than its cockpit.
		static int Inside( SoundPatch.Sampler s ) =>
			s.Wave is not { } w ? 2 : w.Contains( "cockpit", StringComparison.OrdinalIgnoreCase ) || w.Contains( "/int_", StringComparison.OrdinalIgnoreCase ) ? 1
			: w.Contains( "ext_fly_near", StringComparison.OrdinalIgnoreCase ) ? -1 : 0;
		foreach ( var sampler in patch.Samplers.OrderBy( Inside ) )
		{
			var wave = SoundWave.Load( db, sampler.Wave );
			if ( wave is null || wave.Variations.Count == 0 ) continue;
			if ( sampler.Node.Type == "DivisibleLoopPlayerNodeData" )
			{
				var pieces = new List<PcmAudio>();
				float seconds = 0;
				for ( int v = 0; v < wave.Variations.Count && seconds < MaxSeconds; v++ )
					if ( wave.Once( v ) is { } piece ) { pieces.Add( piece ); seconds += piece.Seconds; }
				if ( Join( pieces ) is { } joined ) return joined;
				continue;
			}
			int variation = Math.Clamp( sampler.Variation, 0, wave.Variations.Count - 1 );
			if ( wave.Once( variation ) is { } once ) return once;
		}
		return null;
	}

	// A one-shot patch's layers mixed, mono at 24 kHz, its loudest peak brought to 0.9; null for a single layer.
	static PcmAudio Layers( AssetDatabase db, string asset )
	{
		if ( db is null || asset.EndsWith( "_wave", StringComparison.OrdinalIgnoreCase ) ) return null;
		SoundPatch patch;
		try { patch = SoundPatch.Load( db, asset ); }
		catch { return null; }
		var layers = new List<(float[] Samples, float Gain)>();
		foreach ( var sampler in patch?.Samplers.Where( s => s.Gain > 0.05f ) ?? Enumerable.Empty<SoundPatch.Sampler>() )
		{
			var wave = SoundWave.Load( db, sampler.Wave );
			if ( wave is null || wave.Variations.Count == 0 ) continue;
			if ( wave.Once( Math.Clamp( sampler.Variation, 0, wave.Variations.Count - 1 ) ) is not { Frames: > 0 } once ) continue;
			layers.Add( (Resample( once.Mono(), once.SampleRate, MixRate ), sampler.Gain) );
		}
		if ( layers.Count < 2 ) return null;

		var mix = new float[layers.Max( l => l.Samples.Length )];
		foreach ( var (samples, gain) in layers )
			for ( int i = 0; i < samples.Length; i++ ) mix[i] += samples[i] * gain;
		float peak = mix.Max( MathF.Abs );
		float scale = peak > 0 ? 0.9f / peak : 1;
		return new PcmAudio { Channels = 1, SampleRate = MixRate, Samples = mix.Select( v => (short)Math.Clamp( v * scale * 32767, -32768, 32767 ) ).ToArray() };
	}

	const int MixRate = 24000;

	static float[] Resample( float[] samples, int from, int to )
	{
		if ( from == to || from <= 0 ) return samples;
		var result = new float[(int)((long)samples.Length * to / from)];
		for ( int i = 0; i < result.Length; i++ )
		{
			float x = (float)i * from / to;
			int a = Math.Min( (int)x, samples.Length - 1 ), b = Math.Min( a + 1, samples.Length - 1 );
			result[i] = samples[a] + (samples[b] - samples[a]) * (x - a);
		}
		return result;
	}

	static PcmAudio Join( List<PcmAudio> pieces )
	{
		if ( pieces.Count == 0 ) return null;
		var first = pieces[0];
		var same = pieces.Where( p => p.Channels == first.Channels && p.SampleRate == first.SampleRate ).ToList();
		return new PcmAudio { Channels = first.Channels, SampleRate = first.SampleRate, Samples = same.SelectMany( p => p.Samples ).ToArray() };
	}

	// Folds down to 1 or 2 channels: quad's rear pair onto the front, the rest averaged.
	static PcmAudio Fold( PcmAudio pcm, int channels )
	{
		if ( pcm.Channels == channels || (channels == 2 && pcm.Channels == 1) ) return pcm;
		int frames = pcm.Frames, from = pcm.Channels;
		var samples = new short[frames * channels];
		for ( int f = 0; f < frames; f++ )
		{
			if ( channels == 1 )
			{
				int sum = 0;
				for ( int c = 0; c < from; c++ ) sum += pcm.Samples[f * from + c];
				samples[f] = (short)(sum / from);
				continue;
			}
			// Even channels left, odd right.
			int left = 0, right = 0, nl = 0, nr = 0;
			for ( int c = 0; c < from; c++ )
				if ( c % 2 == 0 ) { left += pcm.Samples[f * from + c]; nl++; } else { right += pcm.Samples[f * from + c]; nr++; }
			samples[f * 2] = (short)(left / Math.Max( 1, nl ));
			samples[f * 2 + 1] = (short)(nr > 0 ? right / nr : left / Math.Max( 1, nl ));
		}
		return new PcmAudio { Channels = channels, SampleRate = pcm.SampleRate, Samples = samples };
	}

	// Halves the sample rate from 32 kHz up: ambience doesn't need the top octave.
	static PcmAudio Halve( PcmAudio pcm )
	{
		if ( pcm.SampleRate < 32000 ) return pcm;
		int frames = pcm.Frames / 2, ch = pcm.Channels;
		var samples = new short[frames * ch];
		for ( int f = 0; f < frames; f++ )
			for ( int c = 0; c < ch; c++ )
				samples[f * ch + c] = (short)((pcm.Samples[2 * f * ch + c] + pcm.Samples[(2 * f + 1) * ch + c]) / 2);
		return new PcmAudio { Channels = ch, SampleRate = pcm.SampleRate / 2, Samples = samples };
	}
}
