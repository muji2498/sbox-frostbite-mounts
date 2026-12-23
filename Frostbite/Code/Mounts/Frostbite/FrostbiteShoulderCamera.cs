using System;

namespace FrostbiteMounts;

/// <summary>
/// Puts the third person camera over the player's shoulder while its weapon is held by the local player. A key of its own
/// swaps shoulders.
/// </summary>
[Title( "Frostbite Shoulder Camera" ), Category( "Frostbite" ), Icon( "switch_camera" )]
public sealed class FrostbiteShoulderCamera : Component, ICameraModifier
{
	/// <summary>
	/// The shoulder the camera is over, kept between weapons and sessions.
	/// </summary>
	[ConVar( "frostbite_left_shoulder", ConVarFlags.Saved, Help = "Put the over the shoulder camera on the left (0 for the right)" )]
	public static bool LeftShoulder { get; set; }

	/// <summary>
	/// The key that swaps shoulders in third person. A mount can't add to the game's key binds, so it's a setting of its own.
	/// </summary>
	[ConVar( "frostbite_shoulder_key", ConVarFlags.Saved, Help = "The key that swaps the over the shoulder camera's side, such as j or mouse5" )]
	public static string SwapKey { get; set; } = "j";

	/// <summary>The height above the feet the camera turns around, standing and crouched, in inches.</summary>
	[Property] public float Height { get; set; } = 70;
	[Property] public float CrouchedHeight { get; set; } = 52;
	/// <summary>How far to the side of the player and behind them it stands, in inches.</summary>
	[Property] public float Side { get; set; } = 18;
	[Property] public float Distance { get; set; } = 88;
	/// <summary>The room it keeps from walls, in inches.</summary>
	[Property] public float Radius { get; set; } = 6.5f;
	/// <summary>Roughly how many seconds it takes to change shoulders or follow a crouch, and to move out behind the player.</summary>
	[Property] public float SwapTime { get; set; } = 0.2f;
	[Property] public float ReturnTime { get; set; } = 0.2f;

	// How quickly it evens out steps and pulls in from what's in the way, per second.
	const float StepRate = 25;
	const float PullInRate = 30;
	// How far back it starts from, coming out of first person, as a fraction.
	const float StartBack = 0.2f;

	PlayerController _owner;

	// Where the camera is on its way: -1 left .. 1 right, the height it turns around, and the fractions of its way out to the
	// shoulder and back that there's room for.
	bool _placed;
	float _shoulder, _height, _out, _back, _feet;
	float _shoulderSpeed, _heightSpeed, _outSpeed, _backSpeed;

	/// <summary>Whether the local player is looking through it.</summary>
	public bool Showing => _owner.IsValid() && _owner.UseCameraControls && _owner.ThirdPerson;

	protected override void OnUpdate()
	{
		var owner = GetComponent<BaseCombatWeapon>() is { IsValid: true, IsActive: true } weapon ? weapon.Owner : null;
		_owner = owner is { IsValid: true, IsProxy: false } ? owner : null;

		if ( Showing && !string.IsNullOrEmpty( SwapKey ) && Input.Keyboard.Pressed( SwapKey ) ) LeftShoulder = !LeftShoulder;
	}

	protected override void OnDisabled()
	{
		_owner = null;
		_placed = false;
	}

	// After the player's own camera, before the game's view pass, whose seats and drives place it themselves.
	int ICameraModifier.CameraOrder => 10;

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		// Every camera in the scene comes through here; only the player's is placed.
		if ( Scene.Camera != camera ) return;
		if ( !Showing )
		{
			_placed = false;
			return;
		}

		var owner = _owner;
		float scale = MathF.Abs( owner.WorldTransform.UniformScale );
		float shoulder = LeftShoulder ? -1 : 1, height = (owner.IsDucking ? CrouchedHeight : Height) * scale;
		var feet = owner.WorldPosition;

		if ( !_placed )
		{
			// Out of first person it glides from the eyes.
			_shoulder = shoulder;
			_height = owner.EyePosition.z - feet.z;
			_feet = feet.z;
			_out = 0;
			_back = StartBack;
			_shoulderSpeed = _heightSpeed = _outSpeed = _backSpeed = 0;
			_placed = true;
		}
		_shoulder = MathX.SmoothDamp( _shoulder, shoulder, ref _shoulderSpeed, SwapTime, Time.Delta );
		_height = MathX.SmoothDamp( _height, height, ref _heightSpeed, SwapTime, Time.Delta );
		_feet = owner.IsAirborne ? feet.z : Approach( _feet, feet.z, StepRate );

		// Up from the eyes, out to the shoulder, then back: each as far as there's room.
		var eye = owner.EyePosition;
		var top = feet.WithZ( _feet + _height );
		var pivot = eye + (top - eye) * Room( eye, top, scale );

		var side = view.Rotation.Right * (_shoulder * Side * scale);
		_out = Extend( _out, Room( pivot, pivot + side, scale ), ref _outSpeed );
		pivot += side * _out;

		var behind = view.Rotation.Backward * (Distance * scale);
		_back = Extend( _back, Room( pivot, pivot + behind, scale ), ref _backSpeed );

		view.Position = pivot + behind * _back;
	}

	static float Approach( float from, float to, float rate ) => MathX.Lerp( from, to, 1 - MathF.Exp( -rate * Time.Delta ) );

	// Quickly in when something's in the way, easing back out after.
	float Extend( float now, float room, ref float speed )
	{
		if ( room >= now ) return MathX.SmoothDamp( now, room, ref speed, ReturnTime, Time.Delta );
		speed = 0;
		return Approach( now, room, PullInRate );
	}

	// How much of the way is clear, as a fraction.
	float Room( Vector3 from, Vector3 to, float scale )
	{
		var trace = Scene.Trace.FromTo( from, to ).Radius( Radius * scale )
			.IgnoreGameObjectHierarchy( _owner.GameObject.Root )
			.WithoutTags( _owner.CameraCollisionIgnore )
			.WithoutTags( "projectile", "trigger" )
			.Run();
		return trace.StartedSolid ? 0 : trace.Hit ? trace.Fraction : 1;
	}
}
