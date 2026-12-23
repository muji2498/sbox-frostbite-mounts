using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
using Frostbite.Audio;

namespace FrostbiteMounts.Bf4;

/// <summary>
/// One gun's sounds, shared by its sound resources.
/// </summary>
sealed class WeaponAudio
{
	public static readonly string[] CueClips = { "ReloadClipFull", "ReloadFull", "Reload", "ReloadClipEmpty", "ReloadEmpty", "BoltAction", "Deploy" };

	public static string SoundPath( Bf4WeaponInfo w, string key ) => $"sounds/bf4/{w.Id}/{key}.vsnd";
	public static string ClipKey( string clip ) => $"clip_{clip}";
	public static readonly string[] Keys = new[] { "fire", "dryfire", "deploy" }.Concat( CueClips.Select( ClipKey ) ).ToArray();

	public WeaponSounds Sounds { get; private set; }

	// The clips' cue sounds, built on first use: they need the level's animation set.
	public Dictionary<string, PcmAudio> Clips => _clips.Value;
	Lazy<Dictionary<string, PcmAudio>> _clips = new( () => new() );

	static readonly ConcurrentDictionary<string, Lazy<WeaponAudio>> Cache = new();

	public static WeaponAudio Get( AssetDatabase db, Bf4WeaponInfo info ) =>
		db is null ? null : Cache.GetOrAdd( info.Id, _ => new Lazy<WeaponAudio>( () => Build( db, info ) ) ).Value;

	public static void Release() => Cache.Clear();

	static WeaponAudio Build( AssetDatabase db, Bf4WeaponInfo info )
	{
		var audio = new WeaponAudio();
		try
		{
			string Name( Guid g ) => db.ResolveFileGuid( g, "sound/" );
			audio.Sounds = WeaponSounds.Read( db, info.FireSound is { } f ? Name( f ) : null, info.Sounds.Select( Name ).Where( n => n is not null ) );
			audio._clips = new Lazy<Dictionary<string, PcmAudio>>( () => audio.ClipCues( db, info ) );
		}
		catch ( Exception e )
		{
			Log.Warning( $"BF4: couldn't build sounds for {info.Id}: {e.Message}" );
		}
		return audio;
	}

	Dictionary<string, PcmAudio> ClipCues( AssetDatabase db, Bf4WeaponInfo info )
	{
		var clips = new Dictionary<string, PcmAudio>( StringComparer.OrdinalIgnoreCase );
		try { AddClipCues( db, info, clips ); }
		catch ( Exception e ) { Log.Warning( $"BF4: couldn't build reload sounds for {info.Id}: {e.Message}" ); }
		return clips;
	}

	void AddClipCues( AssetDatabase db, Bf4WeaponInfo info, Dictionary<string, PcmAudio> clips )
	{
		if ( info.AntState is null || Sounds is null || FirstPersonRig.Get( db ) is not { } fp ) return;
		var bank = AntLibrary.LoadBank( db, info.AntState );
		if ( bank is null ) return;

		foreach ( var clip in CueClips )
		{
			var anim = bank.Objects.Where( o => o.Type.EndsWith( "AnimationAsset", StringComparison.Ordinal ) && ViewModelLoader.CleanName( o.Name ).Equals( clip, StringComparison.OrdinalIgnoreCase ) )
				.OrderBy( o => o.Get( "Additive", false ) ).FirstOrDefault();
			if ( anim is null ) continue;

			var tags = fp.Animations.SequenceTags( anim );
			if ( tags.Count == 0 ) continue;

			float duration = PlayedDuration( info, clip );
			if ( duration <= 0 )
			{
				try { duration = fp.Animations.Decode( anim )?.Duration ?? 0; } catch { duration = 0; }
			}
			if ( duration <= 0 ) continue;

			if ( Sounds.Sequence( tags, duration ) is { } mixed ) clips[clip] = mixed;
		}
	}

	// How long the view model plays a clip for (0: its own length).
	static float PlayedDuration( Bf4WeaponInfo info, string clip )
	{
		if ( clip == "BoltAction" ) return WeaponPrefab.CycleTimeOf( info );
		if ( clip.StartsWith( "Reload", StringComparison.Ordinal ) ) return WeaponPrefab.IsIncremental( info ) ? 0 : WeaponPrefab.ReloadTimeOf( info );
		return 0;
	}

	public PcmAudio Find( string key ) => key switch
	{
		"fire" => Sounds?.Fire,
		"dryfire" => Sounds?.DryFire,
		"deploy" => Sounds?.Deploy,
		_ when key.StartsWith( "clip_", StringComparison.Ordinal ) => Clips.GetValueOrDefault( key[5..] ),
		_ => null,
	};
}

sealed class WeaponSoundLoader( Bf4WeaponInfo info, string key ) : ResourceLoader<Mount>
{
	protected override object Load()
	{
		var pcm = WeaponAudio.Get( Host.Database, info )?.Find( key );
		// An empty sound rather than an error: callers only reference keys the gun has.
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
