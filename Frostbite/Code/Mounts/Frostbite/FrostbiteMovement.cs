using System;
using Sandbox.Movement;

namespace FrostbiteMounts;

/// <summary>
/// Applies a game's soldier movement speeds, jump height and directional evade dash while its weapon is held by the local
/// player, restoring the player controller's own values when holstered or removed.
/// </summary>
[Title( "Frostbite Movement" ), Category( "Frostbite" ), Icon( "directions_run" )]
public sealed class FrostbiteMovement : Component
{
	/// <summary>Standing walk, sprint, crouched and jump speeds, in inches per second.</summary>
	[Property, Group( "Movement" )] public float WalkSpeed { get; set; }
	[Property, Group( "Movement" )] public float RunSpeed { get; set; }
	[Property, Group( "Movement" )] public float DuckedSpeed { get; set; }
	[Property, Group( "Movement" )] public float JumpSpeed { get; set; }

	/// <summary>Speed multipliers when moving backward or sideways on the ground.</summary>
	[Property, Group( "Movement" )] public float BackwardScale { get; set; } = 1;
	[Property, Group( "Movement" )] public float StrafeScale { get; set; } = 1;

	/// <summary>Directional combat roll / evade: charges, burst duration, recharge per charge and burst speed (in/s).</summary>
	[Property, Group( "Evade" )] public int MaxEvadeCharges { get; set; }
	[Property, Group( "Evade" )] public float EvadeDuration { get; set; } = 0.75f;
	[Property, Group( "Evade" )] public float EvadeRechargeTime { get; set; } = 2.2f;
	[Property, Group( "Evade" )] public float EvadeSpeed { get; set; } = 340f;

	/// <summary>Optional ANT2 clips for the 3p combat roll, retargeted onto the player's body skeleton.</summary>
	[Property, Group( "Evade" )] public string EvadeMount { get; set; }
	[Property, Group( "Evade" )] public string EvadeSkeleton { get; set; }
	[Property, Group( "Evade" )] public string EvadeBank { get; set; }
	[Property, Group( "Evade" )] public string EvadeFrontClip { get; set; }
	[Property, Group( "Evade" )] public string EvadeBackClip { get; set; }
	[Property, Group( "Evade" )] public string EvadeLeftClip { get; set; }
	[Property, Group( "Evade" )] public string EvadeRightClip { get; set; }

	/// <summary>Whole evade charges currently ready.</summary>
	public int EvadeCharges => Math.Clamp( (int)MathF.Floor( _evadeInit ? _evadePool : MaxEvadeCharges ), 0, Math.Max( 0, MaxEvadeCharges ) );

	/// <summary>Fraction of all evade charges currently filled, 0 to 1.</summary>
	public float EvadeProgress => MaxEvadeCharges > 0 ? Math.Clamp( (_evadeInit ? _evadePool : MaxEvadeCharges) / MaxEvadeCharges, 0, 1 ) : 0;

	public bool IsEvading => _evadeMode is { IsValid: true, IsEvading: true };

	PlayerController _applied;
	FrostbiteEvadeMoveMode _evadeMode;
	float _origWalk, _origRun, _origDucked, _origJump;
	bool _origRunByDefault;

	float _evadePool;
	bool _evadeInit;
	TimeSince _sinceDuckTap = 10f;

	BaseCombatWeapon Weapon => GetComponent<BaseCombatWeapon>();

	protected override void OnUpdate()
	{
		var weapon = Weapon;
		var owner = weapon is { IsValid: true, IsActive: true } ? weapon.Owner : null;
		bool active = owner is { IsValid: true, IsProxy: false };

		if ( !active )
		{
			Restore();
			return;
		}

		if ( !_evadeInit )
		{
			_evadeInit = true;
			_evadePool = MaxEvadeCharges;
		}

		Apply( owner );
		UpdateEvade( owner );
	}

	protected override void OnFixedUpdate()
	{
		if ( !_applied.IsValid() || _applied.IsProxy || IsEvading ) return;

		// Directional ground speed scaling (slightly slower backpedaling and strafing).
		if ( !_applied.IsAirborne && !_applied.IsSwimming && !_applied.IsClimbing )
		{
			var wish = _applied.WishVelocity.WithZ( 0 );
			if ( wish.LengthSquared > 1f )
			{
				float scale = GroundSpeedScale( _applied, wish.Normal );
				if ( scale < 0.999f )
				{
					float max = (Input.Down( "run" ) ? RunSpeed : _applied.IsDucking ? DuckedSpeed : WalkSpeed) * scale;
					var horiz = _applied.Velocity.WithZ( 0 );
					if ( max > 0 && horiz.Length > max && _applied.Body.IsValid() )
						_applied.Body.Velocity = horiz.Normal * max + Vector3.Up * _applied.Velocity.z;
				}
			}
		}
	}

	/// <summary>Speed multiplier for moving along a horizontal direction, given where the player faces.</summary>
	internal float GroundSpeedScale( PlayerController owner, Vector3 direction )
	{
		var yaw = owner.EyeAngles.WithPitch( 0 ).ToRotation();
		if ( Vector3.Dot( direction, yaw.Forward ) < -0.25f ) return BackwardScale;
		return MathF.Abs( Vector3.Dot( direction, yaw.Right ) ) > 0.6f ? StrafeScale : 1f;
	}

	void UpdateEvade( PlayerController owner )
	{
		if ( MaxEvadeCharges <= 0 ) return;

		if ( _evadePool < MaxEvadeCharges && EvadeRechargeTime > 0 )
			_evadePool = MathF.Min( MaxEvadeCharges, _evadePool + Time.Delta / EvadeRechargeTime );

		// Trigger combat roll on Left Alt (Walk) or double-tapping Crouch (Duck).
		bool doubleTapDuck = false;
		if ( Input.Pressed( "duck" ) )
		{
			if ( _sinceDuckTap < 0.35f )
			{
				doubleTapDuck = true;
				_sinceDuckTap = 10f;
			}
			else _sinceDuckTap = 0;
		}
		bool rollPressed = doubleTapDuck || Input.Pressed( "walk" );
		if ( !rollPressed ) return;

		TryEvade( owner );
	}

	/// <summary>Starts an evade burst in the player's current move direction (or forward if still) if a charge is ready.</summary>
	public bool TryEvade( PlayerController owner = null )
	{
		owner ??= _applied;
		if ( !owner.IsValid() || !_evadeMode.IsValid() || _evadeMode.IsEvading ) return false;
		if ( !_evadeInit ) { _evadeInit = true; _evadePool = MaxEvadeCharges; }
		if ( _evadePool < 1f || owner.IsAirborne || owner.IsSwimming || owner.IsClimbing ) return false;

		var move = Input.AnalogMove;
		var yaw = owner.EyeAngles.WithPitch( 0 ).ToRotation();
		var dir = move.LengthSquared > 0.01f
			? (yaw.Forward * move.x + yaw.Left * move.y).WithZ( 0 ).Normal
			: yaw.Forward.WithZ( 0 ).Normal;

		var clips = owner.Renderer.IsValid()
			? FrostbiteEvadeClips.TryGetCached( EvadeMount, EvadeSkeleton, EvadeBank, EvadeFrontClip, EvadeBackClip, EvadeLeftClip, EvadeRightClip, owner.Renderer.Model )
			: null;
		if ( clips is null && owner.Renderer.IsValid() )
			FrostbiteEvadeClips.Preload( EvadeMount, EvadeSkeleton, EvadeBank, EvadeFrontClip, EvadeBackClip, EvadeLeftClip, EvadeRightClip, owner.Renderer.Model );
		float fwd = Vector3.Dot( dir, yaw.Forward );
		float right = Vector3.Dot( dir, yaw.Right );
		var clip = clips is { Any: true }
			? MathF.Abs( fwd ) >= MathF.Abs( right )
				? (fwd >= 0 ? clips.Front ?? clips.Back : clips.Back ?? clips.Front)
				: (right >= 0 ? clips.Right ?? clips.Left : clips.Left ?? clips.Right)
			: null;

		_evadePool -= 1f;
		_evadeMode.Begin( this, dir, EvadeDuration, EvadeSpeed, clip );
		return true;
	}

	void Apply( PlayerController owner )
	{
		if ( _applied == owner )
		{
			if ( !_evadeMode.IsValid() ) _evadeMode = owner.GameObject.Components.GetOrCreate<FrostbiteEvadeMoveMode>();
			return;
		}
		Restore();
		_applied = owner;
		_origWalk = owner.WalkSpeed;
		_origRun = owner.RunSpeed;
		_origDucked = owner.DuckedSpeed;
		_origJump = owner.JumpSpeed;
		_origRunByDefault = owner.RunByDefault;

		if ( WalkSpeed > 0 ) owner.WalkSpeed = WalkSpeed;
		if ( RunSpeed > 0 ) owner.RunSpeed = RunSpeed;
		if ( DuckedSpeed > 0 ) owner.DuckedSpeed = DuckedSpeed;
		if ( JumpSpeed > 0 ) owner.JumpSpeed = JumpSpeed;
		owner.RunByDefault = false;

		_evadeMode = owner.GameObject.Components.GetOrCreate<FrostbiteEvadeMoveMode>();
		if ( owner.Renderer.IsValid() )
			FrostbiteEvadeClips.Preload( EvadeMount, EvadeSkeleton, EvadeBank, EvadeFrontClip, EvadeBackClip, EvadeLeftClip, EvadeRightClip, owner.Renderer.Model );
	}

	void Restore()
	{
		if ( _evadeMode.IsValid() )
		{
			_evadeMode.Cancel();
			_evadeMode.Destroy();
		}
		_evadeMode = null;

		if ( _applied is null ) return;
		if ( _applied.IsValid() )
		{
			_applied.WalkSpeed = _origWalk;
			_applied.RunSpeed = _origRun;
			_applied.DuckedSpeed = _origDucked;
			_applied.JumpSpeed = _origJump;
			_applied.RunByDefault = _origRunByDefault;
		}
		_applied = null;
	}

	protected override void OnDisabled() => Restore();
	protected override void OnDestroy() => Restore();
}

/// <summary>
/// PlayerController MoveMode that takes over during a directional evade roll so normal ground friction and walk
/// acceleration don't cancel the burst, playing the game's retargeted ANT roll clip on the character skeleton.
/// The burst eases into the speed the player's input asks for and the animgraph is kept moving at that speed under the
/// roll, so walking or running carries straight on when the roll ends.
/// </summary>
public sealed class FrostbiteEvadeMoveMode : MoveMode
{
	/// <summary>Fraction of the roll over which the burst is spent.</summary>
	const float BurstFraction = 0.72f;
	/// <summary>Fraction of the roll over which its clip fades in.</summary>
	const float FadeInFraction = 0.12f;
	/// <summary>Seconds the clip takes to fade out into the animgraph once the body is back on its feet.</summary>
	const float FadeOutTime = 0.3f;

	FrostbiteMovement _movement;
	Vector3 _direction;
	Rotation _baseYaw;
	float _duration;
	float _recoverTime;
	float _burstTime;
	float _fadeInTime;
	float _startTime;
	float _remaining;
	float _speed;
	FrostbiteEvadeClips.RetargetedClip _clip;
	Transform[] _poseBuffer;
	Transform[] _animBuffer;
	Transform[] _blendBuffer;

	public bool IsEvading => _remaining > 0;
	public override bool AllowGrounding => true;
	public override bool AllowFalling => true;

	bool DuckHeld => !string.IsNullOrWhiteSpace( Controller.DuckButton ) && Input.Down( Controller.DuckButton );

	public override bool IsStandableSurface( in SceneTraceResult result ) =>
		Vector3.GetAngle( Vector3.Up, result.Normal ) <= 45f;

	/// <summary>Starts a roll, lasting until its clip has recovered and faded out, or <paramref name="duration"/> without one.</summary>
	internal void Begin( FrostbiteMovement movement, Vector3 direction, float duration, float speed, FrostbiteEvadeClips.RetargetedClip clip = null )
	{
		float length = MathF.Max( clip?.Duration ?? duration, 0.1f );
		_movement = movement;
		_direction = direction.WithZ( 0 ).Normal;
		_baseYaw = Controller.IsValid() ? Controller.EyeAngles.WithPitch( 0 ).ToRotation() : Rotation.LookAt( _direction, Vector3.Up );
		_recoverTime = length * (clip?.Recovery ?? BurstFraction);
		_duration = clip is null ? length : MathF.Min( length, _recoverTime + FadeOutTime );
		_burstTime = MathF.Min( length * BurstFraction, _duration );
		_fadeInTime = length * FadeInFraction;
		_startTime = Time.Now;
		_remaining = _duration;
		_speed = speed;
		_clip = clip;
	}

	public void Cancel()
	{
		_remaining = 0;
		_clip = null;
		ClearPose();
	}

	public override int Score( PlayerController controller ) => _remaining > 0 ? 100 : -100;

	public override void OnModeEnd( MoveMode next )
	{
		base.OnModeEnd( next );
		_clip = null;
		ClearPose();
	}

	void ClearPose()
	{
		if ( !Controller.IsValid() || !Controller.Renderer.IsValid() ) return;
		Controller.Renderer.SceneModel?.ClearBoneOverrides();
		Controller.Renderer.LocalPosition = Vector3.Zero;
	}

	/// <summary>The velocity the player's input asks for on foot, regardless of the crouch the roll itself puts them in.</summary>
	public override Vector3 UpdateMove( Rotation eyes, Vector3 input )
	{
		var direction = (eyes.Angles() with { pitch = 0 }).ToRotation() * input.ClampLength( 1 );
		if ( direction.IsNearlyZero( 0.1f ) ) return Vector3.Zero;

		bool run = Input.Down( Controller.AltMoveButton ) != Controller.RunByDefault;
		float speed = DuckHeld ? Controller.DuckedSpeed : run ? Controller.RunSpeed : Controller.WalkSpeed;
		return direction.WithZ( 0 ) * speed;
	}

	public override void AddVelocity()
	{
		if ( _remaining <= 0 || !Controller.IsValid() || !Controller.Body.IsValid() ) return;

		_remaining = MathF.Max( 0, _remaining - Time.Delta );
		float elapsed = _duration - _remaining;

		var onFoot = Controller.WishVelocity.WithZ( 0 );
		if ( _movement.IsValid() ) onFoot *= _movement.GroundSpeedScale( Controller, onFoot.Normal );

		// Strong initial burst, easing into the on-foot velocity rather than a stop.
		float burst = MathF.Pow( 1f - Math.Clamp( elapsed / _burstTime, 0f, 1f ), 0.8f );
		var velocity = Vector3.Lerp( onFoot, _direction * _speed, burst );
		Controller.Body.Velocity = velocity.WithZ( Controller.Body.Velocity.z );

		// Once recovered, the controller's own duck input stands the player up when there's room.
		if ( elapsed < _recoverTime ) Controller.IsDucking = true;
	}

	public override void UpdateRigidBody( Rigidbody body )
	{
		body.Gravity = !Controller.IsValid() || !Controller.IsOnGround;
		body.LinearDamping = 0;
		body.AngularDamping = 1f;
	}

	public override void PrePhysicsStep()
	{
		if ( _remaining > 0 ) TrySteppingUp( 16f );
	}

	public override void PostPhysicsStep()
	{
		if ( _remaining > 0 ) StickToGround( 16f );
	}

	public override void ModifyCamera( ref CameraView view )
	{
		base.ModifyCamera( ref view );
		if ( _remaining <= 0 || !Controller.IsValid() || Controller.ThirdPerson ) return;

		float progress = Math.Clamp( (Time.Now - _startTime) / _duration, 0f, 1f );
		float arc = MathF.Sin( progress * MathF.PI );
		var yaw = Controller.EyeAngles.WithPitch( 0 ).ToRotation();
		float side = Vector3.Dot( _direction, yaw.Right );
		float forward = Vector3.Dot( _direction, yaw.Forward );

		view.Position += Vector3.Down * (16f * arc);
		view.Rotation *= Rotation.From( forward * 10f * arc, 0f, side * 14f * arc );
	}

	public override void UpdateAnimator( SkinnedModelRenderer renderer )
	{
		if ( !renderer.IsValid() ) return;

		// The walk mode smooths its animgraph inputs over time, so it animates the body throughout the roll: when it takes
		// over again its inputs already match how the player is moving.
		if ( GetComponent<MoveModeWalk>() is { } walk ) walk.UpdateAnimator( renderer );
		else base.UpdateAnimator( renderer );

		// The crouch belongs to the roll clip; the animgraph pose it fades into is upright.
		if ( _remaining > 0 && !DuckHeld ) SetAnimatorParameter( renderer, "duck", 0f );

		renderer.LocalPosition = Vector3.Zero;
		ApplyClip( renderer );
	}

	void ApplyClip( SkinnedModelRenderer renderer )
	{
		if ( renderer.SceneModel is not { } sm ) return;
		if ( _remaining <= 0 || _clip is null )
		{
			if ( sm.HasBoneOverrides() ) sm.ClearBoneOverrides();
			return;
		}

		var model = renderer.Model;
		int count = model?.BoneCount ?? 0;
		if ( count == 0 || _clip.Parents is not { } parents || parents.Length != count ) return;
		if ( _poseBuffer is null || _poseBuffer.Length != count )
		{
			_poseBuffer = new Transform[count];
			_animBuffer = new Transform[count];
			_blendBuffer = new Transform[count];
		}

		// Use render-frame time rather than the fixed physics tick timer so interpolation stays smooth at high framerates.
		float elapsed = Time.Now - _startTime;
		_clip.Sample( elapsed / _clip.Duration, _poseBuffer );

		// The roll keeps the heading it started with while the body under it turns with the player's view.
		var heading = renderer.WorldRotation.Inverse * _baseYaw;
		for ( int i = 0; i < count; i++ )
			_poseBuffer[i] = new Transform( heading * _poseBuffer[i].Position, heading * _poseBuffer[i].Rotation, _poseBuffer[i].Scale );

		float fadeIn = SmoothStep( elapsed / _fadeInTime );
		float fadeOut = SmoothStep( (_duration - elapsed) / MathF.Max( _duration - _recoverTime, 0.01f ) );
		float weight = fadeIn * fadeOut;
		if ( weight >= 0.999f )
		{
			for ( int i = 0; i < count; i++ ) sm.SetBoneOverride( i, _poseBuffer[i] );
			return;
		}

		// Read the un-overridden animgraph pose in model space, then blend parent-space rotations with rigid FK so bone lengths
		// never warp. The pose was placed with the scene model's transform, which trails the renderer's while the player moves.
		var worldToModel = sm.Transform;
		var bones = model.Bones.AllBones;
		for ( int i = 0; i < count; i++ )
			_animBuffer[i] = renderer.TryGetBoneTransformAnimation( bones[i], out var animWorld )
				? worldToModel.ToLocal( animWorld )
				: _poseBuffer[i];

		for ( int i = 0; i < count; i++ )
		{
			int p = parents[i];
			if ( p < 0 )
			{
				_blendBuffer[i] = global::Transform.Lerp( _animBuffer[i], _poseBuffer[i], weight, true );
			}
			else
			{
				var animLocal = _animBuffer[p].ToLocal( _animBuffer[i] );
				var rollLocal = _poseBuffer[p].ToLocal( _poseBuffer[i] );
				var localRot = Rotation.Slerp( animLocal.Rotation, rollLocal.Rotation, weight );
				var localPos = Vector3.Lerp( animLocal.Position, rollLocal.Position, weight );
				_blendBuffer[i] = _blendBuffer[p].ToWorld( new Transform( localPos, localRot, _poseBuffer[i].Scale ) );
			}
			sm.SetBoneOverride( i, _blendBuffer[i] );
		}
	}

	static float SmoothStep( float x )
	{
		x = Math.Clamp( x, 0f, 1f );
		return x * x * (3f - 2f * x);
	}
}
