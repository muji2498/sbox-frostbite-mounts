using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Audio;

namespace FrostbiteMounts.Swbf2;

/// <summary>
/// One blaster's sounds, shared by its sound resources.
/// </summary>
sealed class WeaponAudio
{
	public static string SoundPath( Swbf2WeaponInfo w, string key ) => $"sounds/swbf2/{w.Id}/{key}.vsnd";
	public static readonly string[] Keys = { "fire", "dryfire", "deploy", "reload", "zoomin", "zoomout" };

	public PcmAudio Fire { get; private set; }
	public PcmAudio DryFire { get; private set; }
	public PcmAudio Deploy { get; private set; }
	public PcmAudio Reload { get; private set; }
	public PcmAudio ZoomIn { get; private set; }
	public PcmAudio ZoomOut { get; private set; }

	static readonly ConcurrentDictionary<string, Lazy<WeaponAudio>> Cache = new();
	static readonly ConcurrentDictionary<string, Lazy<PcmAudio>> Shared = new();

	public static WeaponAudio Get( AssetDatabase db, Swbf2WeaponInfo info ) =>
		db is null ? null : Cache.GetOrAdd( info.Id, _ => new Lazy<WeaponAudio>( () => Build( db, info ) ) ).Value;

	public static void Release()
	{
		Cache.Clear();
		Shared.Clear();
	}

	static WeaponAudio Build( AssetDatabase db, Swbf2WeaponInfo info )
	{
		var audio = new WeaponAudio();
		try
		{
			var sounds = WeaponSounds.Read( db, info.FireSound, null );
			audio.Fire = sounds?.Fire;

			var foleyClass = info.Category switch
			{
				"heavy" => "heavy",
				"pistols" => "pistol",
				_ => "rifle",
			};
			audio.Deploy = SharedSound( $"deploy_{foleyClass}", () => SwitcherTake( db, DrawSheatheSpc( foleyClass ), 0, 0.7f ) );
			audio.ZoomIn = SharedSound( $"zoomin_{foleyClass}", () => SwitcherTake( db, ZoomInOutSpc( foleyClass ), 0, 0.45f ) );
			audio.ZoomOut = SharedSound( $"zoomout_{foleyClass}", () => SwitcherTake( db, ZoomInOutSpc( foleyClass ), 1, 0.45f ) );
			audio.DryFire = SharedSound( "dryfire", () => WaveTake( db, "sound/weapons/overheat/sw02_weapons_overheat_warning_var_05", 0.6f ) );
			audio.Reload = BuildCooling( db, sounds, info.OverheatPenalty );
		}
		catch ( Exception e )
		{
			Log.Warning( $"SWBF2: couldn't build sounds for {info.Id}: {e.Message}" );
		}
		return audio;
	}

	static string DrawSheatheSpc( string foleyClass ) => foleyClass switch
	{
		"heavy" => "sound/characters/gunfoley/drawsheathe/sw02_characters_gunfoley_drawsheathe_heavyblaster_spc",
		"pistol" => "sound/characters/gunfoley/drawsheathe/sw02_characters_gunfoley_drawsheathe_pistol_spc",
		_ => "sound/characters/gunfoley/drawsheathe/sw02_characters_gunfoley_drawsheathe_blaster_spc",
	};

	static string ZoomInOutSpc( string foleyClass ) => foleyClass switch
	{
		"heavy" => "sound/characters/gunfoley/zoominout/blasterheavy/sw02_characters_gunfoley_zoominout_blasterheavy_01_spc",
		"pistol" => "sound/characters/gunfoley/zoominout/blasterpistol/sw02_characters_gunfoley_zoominout_blasterpistol_01_spc",
		_ => "sound/characters/gunfoley/zoominout/blasterrifle/sw02_characters_gunfoley_zoominout_blasterrifle_01_spc",
	};

	static PcmAudio SharedSound( string key, Func<PcmAudio> build ) =>
		Shared.GetOrAdd( key, _ => new Lazy<PcmAudio>( build ) ).Value;

	static PcmAudio SwitcherTake( AssetDatabase db, string spc, int index, float gain )
	{
		var patch = SoundPatch.Load( db, spc );
		if ( patch is null ) return null;
		foreach ( var s in patch.Samplers )
		{
			var waves = patch.SwitcherWaves( s );
			if ( index < waves.Count && waves[index] is { } wave )
				return WaveTake( db, wave, gain );
		}
		return patch.Samplers.FirstOrDefault()?.Wave is { } fallback ? WaveTake( db, fallback, gain ) : null;
	}

	static PcmAudio WaveTake( AssetDatabase db, string waveName, float gain )
	{
		var wave = SoundWave.Load( db, waveName );
		if ( wave is null || wave.Variations.Count == 0 ) return null;
		var pcm = wave.Once( 0 );
		return pcm is null ? null : WeaponSounds.MixSamples( new[] { (pcm, gain, 1f, 0f) } );
	}

	// Overheat vent at the start of the cooldown, followed by the reset foley and ready chime near the end.
	static PcmAudio BuildCooling( AssetDatabase db, WeaponSounds sounds, float duration )
	{
		var vent = SharedSound( "cool_vent", () => SoundWave.Load( db, "sound/weapons/overheat/sw02_weapons_overheat_manualcooling_var_04" )?.Once( 0 ) );
		var foley = SharedSound( "cool_foley", () => SoundWave.Load( db, "sound/weapons/overheat/sw02_weapons_overheat_manualcooling_resetfoley_generic_var_01" )?.Once( 0 ) );
		var reset = SharedSound( "cool_reset", () => SoundWave.Load( db, "sound/weapons/overheat/sw02_weapons_overheat_reset_var_08" )?.Once( 0 ) );
		float end = MathF.Max( 0.25f, duration - 0.35f );
		var parts = new List<(PcmAudio, float, float, float)>
		{
			(vent, 0.7f, 1f, 0f),
			(foley, 0.5f, 1f, MathF.Max( 0.1f, end - 0.2f )),
			(reset, 0.7f, 1f, end),
		};
		return sounds is not null ? sounds.Mix( parts ) : WeaponSounds.MixSamples( parts );
	}

	public PcmAudio Find( string key ) => key switch
	{
		"fire" => Fire,
		"dryfire" => DryFire,
		"deploy" => Deploy,
		"reload" => Reload,
		"zoomin" => ZoomIn,
		"zoomout" => ZoomOut,
		_ => null,
	};
}

sealed class WeaponSoundLoader( Swbf2WeaponInfo info, string key ) : ResourceLoader<Mount>
{
	protected override object Load()
	{
		var pcm = WeaponAudio.Get( Host.Database, info )?.Find( key );
		var samples = pcm?.Samples ?? new short[480];
		var bytes = new byte[samples.Length * 2];
		Buffer.BlockCopy( samples, 0, bytes, 0, bytes.Length );
		return SoundFile.FromPcm( Path, bytes, new SoundFile.PcmOptions
		{
			Channels = pcm?.Channels ?? 1,
			Rate = (uint)(pcm?.SampleRate ?? WeaponSounds.Rate),
			Bits = 16,
		} );
	}
}
