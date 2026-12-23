using System;

namespace FrostbiteMounts;

/// <summary>
/// Which way cover ahead can be peeked past.
/// </summary>
public enum PeekSide { None, Left, Right, Over }

// Leaning out from cover, for games whose soldiers do it: aiming with a wall or a corner just ahead of the eye leans the
// view out past its edge, to whichever side is open, or up over it when neither is. The shot leaves from there too. Not
// aiming, the gun shows which way it could.
public partial class FrostbiteCombatWeapon
{
	/// <summary>
	/// Aiming next to cover leans out past it. Only games with contextual leaning turn it on.
	/// </summary>
	[Property, Group( "Aim" )] public bool LeansFromCover { get; set; }

	/// <summary>
	/// How close cover must be ahead of the eye to lean out from it.
	/// </summary>
	[Property, Group( "Aim" )] public float CoverReach { get; set; } = 48;
	/// <summary>
	/// How far to the side the way must be clear to lean out.
	/// </summary>
	[Property, Group( "Aim" )] public float CoverSide { get; set; } = 16;

	// How far the eye moves out to the side, and up over cover.
	const float LeanSide = 16;
	const float LeanUp = 14;
	// The view tilts into a sideways lean.
	const float LeanRoll = 10;
	// How quickly the lean follows where it wants to be, per second.
	const float LeanRate = 8;

	// Owned by the shooter, read by the host for the shot: -1 full left to 1 full right, 0 to 1 over the top.
	[Sync] public float Lean { get; set; }
	[Sync] public float Peek { get; set; }

	public override Ray AimRay
	{
		get
		{
			var ray = base.AimRay;
			if ( Lean == 0 && Peek == 0 ) return ray;
			return ray with { Position = ray.Position + LeanOffset( Rotation.LookAt( ray.Forward ) ) };
		}
	}

	Vector3 LeanOffset( Rotation view ) => view.Right * (Lean * LeanSide) + Vector3.Up * (Peek * LeanUp);

	void UpdateLean()
	{
		var (side, up) = WantedLean();
		float k = 1 - MathF.Exp( -LeanRate * Time.Delta );
		float lean = MathX.Lerp( Lean, side, k ), peek = MathX.Lerp( Peek, up, k );
		Lean = MathF.Abs( lean ) < 0.001f ? 0 : lean;
		Peek = peek < 0.001f ? 0 : peek;
	}

	// The side and height to lean to, as fractions of the full lean: only as far as the way out is clear.
	(float Side, float Up) WantedLean() => IsAiming ? CoverOpening() : (0, 0);

	// Where cover ahead opens up: a side (-1 left .. 1 right, as far as it's clear) or the top (0 .. 1).
	(float Side, float Up) CoverOpening()
	{
		var owner = Owner;
		if ( !LeansFromCover || Throwing || !owner.IsValid() || !owner.IsOnGround ) return (0, 0);

		var ray = base.AimRay;
		var view = Rotation.LookAt( ray.Forward );
		if ( !Blocked( ray.Position, ray.Forward, CoverReach ) ) return (0, 0);

		// An open side wins over the top; both open (a post, say): the way the lean already goes, else right.
		float right = OpenTowards( ray, view.Right, CoverSide ), left = OpenTowards( ray, view.Left, CoverSide );
		if ( right > 0 || left > 0 )
			return right > 0 && (left <= 0 || Lean >= 0) ? (right, 0) : (-left, 0);

		return (0, OpenTowards( ray, Vector3.Up, LeanUp ));
	}

	// A hint holds a moment past the cover, so it doesn't flicker along a ragged edge.
	const float PeekHintHold = 0.3f;
	PeekSide _peekHint;
	TimeSince _peekHintSeen;

	PeekSide WantedPeekHint()
	{
		if ( IsAiming || IsReloading ) return PeekSide.None;
		var (side, up) = CoverOpening();
		var now = side > 0 ? PeekSide.Right : side < 0 ? PeekSide.Left : up > 0 ? PeekSide.Over : PeekSide.None;
		if ( now != PeekSide.None )
		{
			_peekHint = now;
			_peekHintSeen = 0;
		}
		else if ( _peekHintSeen > PeekHintHold ) _peekHint = PeekSide.None;
		return _peekHint;
	}

	// How far towards that side the eye can move, as a fraction, if the view ahead is clear from there; 0 otherwise.
	float OpenTowards( Ray ray, Vector3 direction, float distance )
	{
		var move = Trace( ray.Position, ray.Position + direction * distance );
		float fraction = move.Hit ? move.Fraction : 1;
		// Too little room to be worth it.
		if ( fraction < 0.5f ) return 0;
		var from = ray.Position + direction * (distance * fraction);
		return Blocked( from, ray.Forward, CoverReach ) ? 0 : fraction;
	}

	bool Blocked( Vector3 from, Vector3 forward, float distance ) => Trace( from, from + forward * distance ).Hit;

	SceneTraceResult Trace( Vector3 from, Vector3 to ) => Scene.Trace.Ray( from, to ).Radius( 3 )
		.IgnoreGameObjectHierarchy( GameObject.Root )
		.WithoutTags( "projectile", "trigger" )
		.Run();

	void ApplyLean( ref CameraView view )
	{
		if ( Lean == 0 && Peek == 0 ) return;
		view.Position += LeanOffset( view.Rotation );
		view.Rotation *= Rotation.FromRoll( Lean * LeanRoll );
	}
}
