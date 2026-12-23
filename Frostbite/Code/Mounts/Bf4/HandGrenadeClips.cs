using System;
using System.Runtime.CompilerServices;
using Frostbite;
using Frostbite.Ant;

namespace FrostbiteMounts.Bf4;

/// <summary>
/// The soldier's own hand grenade clips: every hand grenade is held, primed and thrown the same way,
/// so a grenade's bank holds none of its own.
/// </summary>
sealed class HandGrenadeClips
{
	const string IdleController = "HandGrenade_IdlePose";
	const string PinPullController = "FireStart";
	const string ThrowController = "FireRelease";

	public AntClip Idle { get; private init; }
	public AntClip PinPull { get; private init; }
	public AntClip Throw { get; private init; }

	// The throw's frame where the grenade leaves the hand: the clip moves it out of sight in one jump.
	public int ReleaseFrame { get; private init; }

	// Seconds from pulling the pin to letting go.
	public float ReleaseTime => (PinPull.FrameCount + ReleaseFrame) / PinPull.Fps;
	public float Duration => (PinPull.FrameCount + Throw.FrameCount) / PinPull.Fps;

	static readonly ConditionalWeakTable<FirstPersonRig, HandGrenadeClips> _cache = new();

	// A grenade whose own bank holds no clips is thrown by hand.
	public static bool ThrownByHand( AssetDatabase db, Bf4WeaponInfo info )
	{
		if ( info.Projectile is not { Fuse: > 0 } ) return false;
		var bank = info.AntState is null ? null : AntLibrary.LoadBank( db, info.AntState );
		return !(bank?.Objects.Any( o => o.Type.EndsWith( "AnimationAsset", StringComparison.Ordinal ) ) ?? false);
	}

	public static HandGrenadeClips Get( FirstPersonRig fp )
	{
		lock ( _cache )
		{
			if ( _cache.TryGetValue( fp, out var known ) ) return known;
			var clips = Load( fp );
			_cache.AddOrUpdate( fp, clips );
			return clips;
		}
	}

	static HandGrenadeClips Load( FirstPersonRig fp )
	{
		var idle = FirstPersonClip( fp, IdleController );
		var pull = FirstPersonClip( fp, PinPullController );
		var toss = FirstPersonClip( fp, ThrowController );
		if ( idle is null || pull is null || toss is null ) return null;
		return new HandGrenadeClips { Idle = idle, PinPull = pull, Throw = toss, ReleaseFrame = Release( toss ) };
	}

	// Controllers share names across the first and third person sets: the first person one moves the camera.
	static AntClip FirstPersonClip( FirstPersonRig fp, string controllerName )
	{
		foreach ( var controller in fp.Animations.Set.Objects )
		{
			if ( controller.Type != "ClipControllerData" || controller.Name != controllerName ) continue;
			if ( fp.Animations.AnimationFor( controller, null ) is not { } anim ) continue;
			AntClip clip;
			try { clip = fp.Animations.Decode( anim, controller ); }
			catch ( Exception e ) { Log.Trace( $"BF4: hand grenade clip {controllerName}: {e.Message}" ); continue; }
			if ( clip is { Additive: false } && clip.Channels.Any( c => c.Name == "CameraJoint" ) ) return clip;
		}
		return null;
	}

	static int Release( AntClip clip )
	{
		var root = clip.Channels.FirstOrDefault( c => c.Kind == AntChannelKind.Position && c.Name == "Wep_Root" );
		if ( root?.Positions is not { Length: > 1 } keys ) return clip.FrameCount / 2;

		int best = keys.Length / 2;
		float biggest = 0;
		for ( int k = 1; k < keys.Length; k++ )
		{
			float step = Vector3.DistanceBetween( keys[k], keys[k - 1] );
			if ( step > biggest ) { biggest = step; best = k; }
		}
		return clip.KeyTimes.Length > best ? clip.KeyTimes[best] : best;
	}
}
