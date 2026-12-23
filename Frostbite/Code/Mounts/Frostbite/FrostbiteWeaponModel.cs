using System;

namespace FrostbiteMounts;

/// <summary>
/// The view model of a mounted Frostbite gun.
/// </summary>
[Title( "Frostbite Weapon Model" ), Category( "Frostbite" ), Icon( "animation" )]
public sealed partial class FrostbiteWeaponModel : BaseWeaponModel
{
	public enum CycleAction { None, Bolt, Pump }

	[Property] public GameObject Pivot { get; set; }

	/// <summary>
	/// Only view models animate: world models are posed by the holder's own animgraph.
	/// </summary>
	[Property] public bool Animate { get; set; } = true;

	/// <summary>
	/// How hard each shot kicks (1: rifle).
	/// </summary>
	[Property, Range( 0, 5 )] public float Punch { get; set; } = 1;

	[Property] public float ReloadDuration { get; set; } = 2.5f;
	[Property] public bool IncrementalReload { get; set; }
	[Property] public float DeployDuration { get; set; } = 0.6f;
	[Property] public CycleAction Cycle { get; set; }
	[Property] public float CycleDuration { get; set; } = 0.8f;
	[Property] public bool Sidearm { get; set; }

	/// <summary>
	/// The point it turns around, in the gun's own space: the receiver, where a hand would hold it.
	/// </summary>
	[Property] public Vector3 RotationCenter { get; set; }

	/// <summary>
	/// Plays the game's own first person clips. The procedural motions they replace switch off; recoil, sway and bob stay on top.
	/// </summary>
	[Property] public bool UseClips { get; set; }

	/// <summary>
	/// Camera recoil in degrees: each shot climbs the view by RecoilUp and pushes it sideways between RecoilSideMin and RecoilSideMax,
	/// positive to the right.
	/// </summary>
	[Property, Group( "Camera Recoil" )] public float RecoilUp { get; set; }
	[Property, Group( "Camera Recoil" )] public float RecoilSideMin { get; set; }
	[Property, Group( "Camera Recoil" )] public float RecoilSideMax { get; set; }
	[Property, Group( "Camera Recoil" )] public float RecoilMax { get; set; } = 10;
	/// <summary>
	/// How quickly each kick is taken up by the view, per second.
	/// </summary>
	[Property, Group( "Camera Recoil" )] public float RecoilDecrease { get; set; } = 20;
	[Property, Group( "Camera Recoil" )] public float FirstShotRecoil { get; set; } = 1;

	/// <summary>
	/// Aimed camera recoil; a negative AimRecoilUp uses the hip values.
	/// </summary>
	[Property, Group( "Camera Recoil" )] public float AimRecoilUp { get; set; } = -1;
	[Property, Group( "Camera Recoil" )] public float AimRecoilSideMin { get; set; }
	[Property, Group( "Camera Recoil" )] public float AimRecoilSideMax { get; set; }
	[Property, Group( "Camera Recoil" )] public float AimRecoilMax { get; set; } = 10;
	[Property, Group( "Camera Recoil" )] public float AimRecoilDecrease { get; set; } = 20;
	[Property, Group( "Aim" )] public float AimInDuration { get; set; } = 0.12f;
	[Property, Group( "Aim" )] public float AimOutDuration { get; set; } = 0.15f;
	public bool IsAiming { get; private set; }
	public bool ScopeView { get; set; }
	/// <summary>
	/// Which way cover ahead could be peeked past: the gun plays in the game's hint ("PeekHint{side}") and holds it
	/// ("PeekHint{side}Pose") while it has those clips.
	/// </summary>
	public PeekSide PeekHint { get; set; }
	[Property] public string FollowBone { get; set; }
	[Property] public Vector3 MuzzleOffset { get; set; }
	[Property] public Vector3 EjectOffset { get; set; }
	[Property, Group( "Sounds" )] public string DeploySoundPath { get; set; }

	/// <summary>
	/// Clips with sound cues, as "Clip=path". Each sound holds the clip's cues at the times they fall, so it starts with the clip.
	/// </summary>
	[Property, Group( "Sounds" )] public List<string> ClipSounds { get; set; } = new();

	Dictionary<string, SoundEvent> _clipSounds;
	SoundHandle _clipSound;

	Transform _rest;
	bool _hasRest;
	HashSet<string> _clips;
	string _playing;
	bool _playingLoops;
	string _queued; // chained once the current one ends
	PlayerController _player;
	const string Sprint = "SprintPose";
	const string Idle = "IdlePose";
	const string Aim = "ZoomPose";
	float _aimBlend; // 0 hip .. 1 aimed

	TimeSince _sinceDeploy = 1000;
	TimeSince _sinceAttack = 1000;
	TimeSince _sinceReload = 1000;
	TimeSince _sinceInsert = 1000;
	TimeSince _sinceReloadEnd = 1000;
	bool _reloading;

	// Recoil spring: x back (inches), y muzzle climb (degrees), z roll (degrees).
	Vector3 _recoil, _recoilVelocity;

	Angles _viewKick;
	float _burstClimb;
	Rotation _lastRotation;
	Vector3 _lastPosition;
	bool _hasLast;
	Angles _sway;
	float _bobCycle, _bobWeight;

	protected override void OnAwake()
	{
		base.OnAwake();
		if ( FrostbiteWeaponSounds.Event( DeploySoundPath ) is { } deploy ) DeploySound = deploy;
	}

	protected override void OnStart()
	{
		base.OnStart();
		CaptureRest();
	}

	public BaseCombatWeapon Weapon { get; set; }
	bool IsEmpty => Weapon.IsValid() && Weapon.UsesClips && Weapon.Clip1 <= 0;

	// A reload in progress keeps playing; it ends in whichever pose is current.
	public void SetAiming( bool aiming )
	{
		if ( aiming == IsAiming ) return;
		IsAiming = aiming;
		if ( _reloading ) return;

		var transition = aiming ? "ZoomIn" : "ZoomOut";
		if ( !UseClips || !HasClip( Aim ) )
		{
			if ( Animate ) PlayClipSound( transition );
			return;
		}

		_queued = null;
		if ( HasClip( transition ) ) Play( Loaded( transition ), aiming ? AimInDuration : AimOutDuration );
		else
		{
			if ( Animate ) PlayClipSound( transition );
			ReturnToIdle();
		}
	}

	// Whether the local player is sprinting: going by speed works whichever button runs.
	bool IsSprinting()
	{
		if ( _sinceAttack < 0.4f || IsAiming ) return false;
		if ( !_player.IsValid() ) _player = Scene?.GetAllComponents<PlayerController>().FirstOrDefault( p => !p.IsProxy );
		if ( !_player.IsValid() || !_player.IsOnGround || _player.IsDucking ) return false;

		// GroundVelocity is a moving platform's.
		var velocity = (_player.Velocity - _player.GroundVelocity).WithZ( 0 );
		float speed = velocity.Length;
		float walk = _player.WalkSpeed, run = _player.RunSpeed;
		float threshold = run > walk + 10 ? walk + (run - walk) * 0.5f : 150;
		if ( speed < threshold ) return false;

		var forward = _player.EyeAngles.WithPitch( 0 ).Forward;
		return Vector3.Dot( velocity / speed, forward ) > 0.7f;
	}

	public override void OnDeploy()
	{
		base.OnDeploy();
		if ( HasClip( "Deploy" ) ) Play( Loaded( "Deploy" ) ); else ReturnToIdle();
		_sinceDeploy = 0;
		_reloading = false;
		_recoil = _recoilVelocity = Vector3.Zero;
		_viewKick = Angles.Zero;
		_hasLast = false;
	}

	public override void OnAttack( Vector3? hitPosition, Vector3? origin )
	{
		base.OnAttack( hitPosition, origin );
		KickView();
		_sinceAttack = 0;

		bool aimed = IsAiming && HasClip( Aim ) && !_reloading;
		string fire = aimed && HasClip( "ZoomFire" ) ? "ZoomFire" : "Fire";
		string bolt = aimed && HasClip( "ZoomBoltAction" ) ? "ZoomBoltAction" : "BoltAction";
		bool cycles = Cycle != CycleAction.None && HasClip( bolt );
		if ( HasClip( fire ) )
		{
			// No crossfade: the slide's kick is in the first couple of frames.
			Play( Loaded( fire ), blend: false );
			_queued = cycles ? bolt : null;
		}
		else if ( cycles ) Play( bolt, CycleDuration );

		// The fire clips carry their own kick, so the spring adds less on top.
		var punch = Punch * Game.Random.Float( 0.85f, 1.15f ) * (UseClips ? 0.5f : 1f);
		_recoilVelocity += new Vector3( 90f * punch, 120f * punch, Game.Random.Float( -40, 40 ) * punch );
	}

	public override void OnDryFire()
	{
		base.OnDryFire();
		_recoilVelocity += new Vector3( 8, 6, 0 );
	}

	public override void OnReloadStart()
	{
		base.OnReloadStart();
		var clip = FirstClip( IncrementalReload ? new[] { "Reload", "ReloadClipFull", "ReloadFull" } : new[] { "ReloadClipFull", "ReloadFull", "Reload", "ReloadClipEmpty", "ReloadEmpty" } );
		if ( clip is not null ) Play( clip, IncrementalReload ? 0 : ReloadDuration );
		else if ( Animate ) PlayClipSound( "Reload" );
		_reloading = true;
		_sinceReload = 0;
		_sinceInsert = 1000;
	}

	public override void OnIncrementalReload()
	{
		base.OnIncrementalReload();
		if ( _playing == "Reload" && ClipsReady && Renderer.Sequence.TimeNormalized > 0.6f ) Play( "Reload" );
		_sinceInsert = 0;
	}

	public override void OnReloadFinish()
	{
		base.OnReloadFinish();
		EndReload();
	}

	public override void OnReloadCancel()
	{
		base.OnReloadCancel();
		StopClipSound();
		ReturnToIdle();
		EndReload();
	}

	void EndReload()
	{
		if ( !_reloading ) return;
		_reloading = false;
		_sinceReloadEnd = 0;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		UpdateClips();
		if ( !Animate || !Pivot.IsValid() ) return;
		CaptureRest();

		float dt = MathF.Min( Time.Delta, 0.05f );
		ApplyViewKick( dt );
		var pos = Vector3.Zero; // x forward, y left, z up
		var ang = Angles.Zero;

		IdleMotion( dt, ref pos, ref ang );
		Recoil( dt, ref pos, ref ang );

		_aimBlend = _aimBlend.LerpTo( IsAiming && HasClip( Aim ) ? 1 : 0, 1 - MathF.Exp( -12 * dt ) );
		float calm = 1 - 0.75f * _aimBlend;
		pos *= calm;
		ang *= calm;
		if ( !HasClip( "Fire" ) && !HasClip( "BoltAction" ) ) CycleAnimation( ref pos, ref ang );
		if ( !UseClips ) Reload( ref pos, ref ang );
		if ( !HasClip( "Deploy" ) ) Deploy( ref pos, ref ang );

		// Turn around the receiver rather than the mesh origin.
		var turn = Rotation.From( ang );
		var local = pos + RotationCenter - turn * RotationCenter;
		Pivot.LocalPosition = _rest.Position + _rest.Rotation * local;
		Pivot.LocalRotation = _rest.Rotation * turn;
	}
}
