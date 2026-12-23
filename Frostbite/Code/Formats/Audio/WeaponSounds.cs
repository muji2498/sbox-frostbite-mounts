using System;
using System.Collections.Generic;
using System.Linq;

namespace Frostbite.Audio;

/// <summary>
/// A gun's sounds, rendered from its sound patch configurations.
/// </summary>
public sealed class WeaponSounds
{
	public const int Rate = 48000;

	public PcmAudio Fire { get; private set; }
	public PcmAudio DryFire { get; private set; }
	public PcmAudio Deploy { get; private set; }

	readonly AssetDatabase _db;
	readonly List<SoundPatch> _patches = new();
	readonly Dictionary<string, SoundWave> _waves = new( StringComparer.OrdinalIgnoreCase );

	WeaponSounds( AssetDatabase db ) { _db = db; }

	const int FoleyDeploy = 0, FoleyTriggerClick = 2;

	public static WeaponSounds Read( AssetDatabase db, string fireConfig, IEnumerable<string> otherConfigs )
	{
		var sounds = new WeaponSounds( db );
		var fire = fireConfig is null ? null : SoundPatch.Load( db, fireConfig );
		if ( fire is not null ) sounds._patches.Add( fire );
		foreach ( var name in otherConfigs ?? Enumerable.Empty<string>() )
			if ( name != fireConfig && SoundPatch.Load( db, name ) is { } p ) sounds._patches.Add( p );

		if ( fire is not null )
		{
			sounds.Fire = sounds.Mix( fire.Samplers.Where( IsShotLayer ).Select( s => (sounds.Take( s ), s.Gain, s.Pitch, 0f) ) );

			var foley = fire.Samplers.FirstOrDefault( s => s.WaveIndexParameter is not null && fire.SwitcherWaves( s ).Count > FoleyTriggerClick );
			if ( foley is not null )
			{
				var waves = fire.SwitcherWaves( foley );
				sounds.Deploy = sounds.Mix( new[] { (sounds.Wave( waves[FoleyDeploy] )?.Once( 0 ), foley.Gain, 1f, 0f) } );
				sounds.DryFire = sounds.Mix( new[] { (sounds.Wave( waves[FoleyTriggerClick] )?.Once( 0 ), foley.Gain, 1f, 0f) } );
			}
		}
		return sounds;
	}

	// Not the foley switcher, not a self-looping layer, not the subwoofer feed, and audible at the gun.
	static bool IsShotLayer( SoundPatch.Sampler s ) =>
		s.WaveIndexParameter is null && s.Loop != 3 && s.Gain > 0.02f &&
		!s.Wave.Split( '/' ).Last().StartsWith( "lfe", StringComparison.OrdinalIgnoreCase );

	public PcmAudio Cue( string tag )
	{
		var cue = tag?.Split( '_' ).Last();
		if ( string.IsNullOrEmpty( cue ) ) return null;

		// The patch's trigger parameters are named after the cue.
		uint hash = FrostbiteHash.Of( cue );
		foreach ( var p in _patches )
			if ( p.Samplers.FirstOrDefault( s => s.TriggerParameter == hash ) is { } s )
				return Mix( new[] { (Take( s ), s.Gain, s.Pitch, 0f) } );

		var token = "_" + cue.ToLowerInvariant() + "_";
		foreach ( var p in _patches )
		{
			var s = p.Samplers.Where( s => s.Wave.ToLowerInvariant().Contains( token ) )
				.OrderByDescending( s => s.Wave.Contains( "_1p", StringComparison.OrdinalIgnoreCase ) ).FirstOrDefault();
			if ( s is not null ) return Mix( new[] { (Take( s ), s.Gain, s.Pitch, 0f) } );
		}
		return null;
	}

	public PcmAudio Sequence( IEnumerable<(string Tag, float Time)> tags, float duration )
	{
		var parts = tags.Select( t => (Cue( t.Tag ), 1f, 1f, t.Time * duration) ).Where( p => p.Item1 is not null ).ToList();
		return parts.Count == 0 ? null : Mix( parts );
	}

	PcmAudio Take( SoundPatch.Sampler s )
	{
		var wave = Wave( s.Wave );
		if ( wave is null || wave.Variations.Count == 0 ) return null;
		return wave.Once( Math.Clamp( s.Variation, 0, wave.Variations.Count - 1 ) );
	}

	SoundWave Wave( string name )
	{
		if ( name is null ) return null;
		if ( !_waves.TryGetValue( name, out var w ) ) _waves[name] = w = SoundWave.Load( _db, name );
		return w;
	}

	// Mixes takes into one mono 48 kHz sound, pulled down only if the sum would clip.
	public PcmAudio Mix( IEnumerable<(PcmAudio Audio, float Gain, float Pitch, float At)> parts ) => MixSamples( parts );

	public static PcmAudio MixSamples( IEnumerable<(PcmAudio Audio, float Gain, float Pitch, float At)> parts )
	{
		var list = parts.Where( p => p.Audio is { Frames: > 0 } && p.Gain > 0 ).ToList();
		if ( list.Count == 0 ) return null;

		int Length( (PcmAudio Audio, float Gain, float Pitch, float At) p ) =>
			(int)(p.At * Rate) + (int)(p.Audio.Frames * (double)Rate / p.Audio.SampleRate / Math.Max( p.Pitch, 0.1f ));
		var mix = new float[list.Max( Length ) + 1];

		foreach ( var p in list )
		{
			var src = p.Audio.Mono();
			double step = (double)p.Audio.SampleRate / Rate * Math.Max( p.Pitch, 0.1f );
			int start = (int)(p.At * Rate);
			for ( int i = 0; start + i < mix.Length; i++ )
			{
				double pos = i * step;
				int a = (int)pos;
				if ( a >= src.Length - 1 ) break;
				float t = (float)(pos - a);
				mix[start + i] += (src[a] + (src[a + 1] - src[a]) * t) * p.Gain;
			}
		}

		float peak = mix.Max( MathF.Abs );
		float scale = peak > 0.98f ? 0.98f / peak : 1;
		var samples = new short[mix.Length];
		for ( int i = 0; i < mix.Length; i++ ) samples[i] = (short)Math.Clamp( mix[i] * scale * 32767f, -32768f, 32767f );
		return new PcmAudio { Samples = samples, Channels = 1, SampleRate = Rate };
	}
}

public static class FrostbiteHash
{
	public static uint Of( string s )
	{
		uint h = 5381;
		foreach ( char c in s ) h = (h * 33) ^ c;
		return h;
	}
}
