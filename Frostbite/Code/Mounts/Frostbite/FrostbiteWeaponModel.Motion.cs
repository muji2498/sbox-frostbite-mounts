using System;

namespace FrostbiteMounts;

public sealed partial class FrostbiteWeaponModel
{
	// View models only exist for the local player holding the gun.
	void KickView()
	{
		bool aimed = IsAiming && AimRecoilUp >= 0;
		float upPerShot = aimed ? AimRecoilUp : RecoilUp, max = aimed ? AimRecoilMax : RecoilMax;
		float sideMin = aimed ? AimRecoilSideMin : RecoilSideMin, sideMax = aimed ? AimRecoilSideMax : RecoilSideMax;
		if ( !Animate || (upPerShot <= 0 && sideMin == 0 && sideMax == 0) ) return;

		bool first = _sinceAttack > 0.3f;
		if ( first ) _burstClimb = 0;
		float scale = first ? FirstShotRecoil : 1;

		float up = MathF.Min( upPerShot * scale, MathF.Max( 0, max - _burstClimb ) );
		_burstClimb += up;
		float side = Game.Random.Float( MathF.Min( sideMin, sideMax ), MathF.Max( sideMin, sideMax ) ) * scale;

		// Pitch is down-positive, yaw left-positive: a positive side kick goes right.
		_viewKick += new Angles( -up, -side, 0 );
	}

	void ApplyViewKick( float dt )
	{
		if ( _viewKick.pitch == 0 && _viewKick.yaw == 0 ) return;
		if ( !_player.IsValid() ) _player = Scene?.GetAllComponents<PlayerController>().FirstOrDefault( p => !p.IsProxy );
		if ( !_player.IsValid() ) { _viewKick = Angles.Zero; return; }

		float frac = 1 - MathF.Exp( -MathF.Max( IsAiming && AimRecoilUp >= 0 ? AimRecoilDecrease : RecoilDecrease, 1 ) * dt );
		var step = new Angles( _viewKick.pitch * frac, _viewKick.yaw * frac, 0 );
		if ( MathF.Abs( _viewKick.pitch ) < 0.001f && MathF.Abs( _viewKick.yaw ) < 0.001f ) step = _viewKick;
		_viewKick -= step;

		var eye = _player.EyeAngles;
		eye.pitch = Math.Clamp( eye.pitch + step.pitch, -89, 89 );
		eye.yaw += step.yaw;
		_player.EyeAngles = eye;
	}

	void IdleMotion( float dt, ref Vector3 pos, ref Angles ang )
	{
		float t = Time.Now;
		pos += new Vector3( 0, MathF.Sin( t * 0.9f ) * 0.08f, MathF.Sin( t * 1.8f ) * 0.1f );
		ang += new Angles( MathF.Sin( t * 1.1f ) * 0.3f, MathF.Sin( t * 0.7f ) * 0.3f, 0 );

		var rot = WorldRotation;
		var position = WorldPosition;
		if ( !_hasLast ) { _lastRotation = rot; _lastPosition = position; _hasLast = true; }

		var delta = (_lastRotation.Inverse * rot).Angles();
		var target = new Angles( -delta.pitch, -delta.yaw, 0 ) * (1f / MathF.Max( dt, 0.001f )) * 0.02f;
		target = new Angles( Math.Clamp( target.pitch, -6, 6 ), Math.Clamp( target.yaw, -6, 6 ), 0 );
		_sway = Angles.Lerp( _sway, target, 1 - MathF.Exp( -10 * dt ) );
		ang += new Angles( _sway.pitch, _sway.yaw, -_sway.yaw * 0.6f );
		pos += new Vector3( 0, _sway.yaw * 0.08f, _sway.pitch * 0.06f );

		// Walk bob from how fast the camera moves along the ground.
		var velocity = (position - _lastPosition) / MathF.Max( dt, 0.001f );
		float speed = velocity.WithZ( 0 ).Length;
		if ( speed > 1000 ) speed = 0; // teleport / respawn
		_bobWeight = _bobWeight.LerpTo( Math.Clamp( speed / 200f, 0, 1.5f ), 1 - MathF.Exp( -8 * dt ) );
		_bobCycle += dt * (4f + speed * 0.025f);
		pos += new Vector3( 0, MathF.Sin( _bobCycle ) * 0.5f, -MathF.Abs( MathF.Cos( _bobCycle ) ) * 0.4f ) * _bobWeight;
		ang += new Angles( MathF.Abs( MathF.Cos( _bobCycle ) ) * 1f, 0, MathF.Sin( _bobCycle ) * 1.5f ) * _bobWeight;

		_lastRotation = rot;
		_lastPosition = position;
	}

	void Recoil( float dt, ref Vector3 pos, ref Angles ang )
	{
		const float stiffness = 220f, damping = 18f;
		var accel = -_recoil * stiffness - _recoilVelocity * damping;
		_recoilVelocity += accel * dt;
		_recoil += _recoilVelocity * dt;

		pos += new Vector3( -_recoil.x * 0.25f, 0, _recoil.y * 0.03f );
		ang += new Angles( -_recoil.y * 0.45f, _recoil.z * 0.05f, _recoil.z * 0.12f );
	}

	void CycleAnimation( ref Vector3 pos, ref Angles ang )
	{
		if ( Cycle == CycleAction.None || _reloading ) return;

		const float delay = 0.15f;
		float t = (_sinceAttack - delay) / CycleDuration;
		if ( t <= 0 || t >= 1 ) return;

		float w = Bell( t );
		if ( Cycle == CycleAction.Bolt )
		{
			ang += new Angles( -4 * w, 6 * w, -22 * w );
			pos += new Vector3( -1.5f * w, 1 * w, -1.2f * w );
		}
		else
		{
			float stroke = MathF.Sin( t * MathF.PI * 2 ) * w;
			pos += new Vector3( -2.2f * MathF.Max( 0, stroke ), 0, -0.6f * w );
			ang += new Angles( 3 * w, 0, -6 * w );
		}
	}

	void Reload( ref Vector3 pos, ref Angles ang )
	{
		float tilt;
		float roll = Sidearm ? 14 : 28;

		if ( _reloading )
		{
			if ( IncrementalReload )
			{
				tilt = Ease( Math.Clamp( _sinceReload / 0.3f, 0, 1 ) );
				float insert = _sinceInsert < 0.35f ? Bell( _sinceInsert / 0.35f ) : 0;
				pos += new Vector3( 0, 0, insert * 0.8f );
				ang += new Angles( -insert * 3, 0, insert * 4 );
			}
			else
			{
				float t = Math.Clamp( _sinceReload / MathF.Max( ReloadDuration, 0.3f ), 0, 1 );

				// In over the first 20%, out over the last 20%.
				tilt = t < 0.2f ? Ease( t / 0.2f ) : t > 0.8f ? 1 - Ease( (t - 0.8f) / 0.2f ) : 1;

				// 25-45%: magazine pulled
				if ( t > 0.25f && t < 0.45f ) pos += new Vector3( 0, 0, -1.6f * Bell( (t - 0.25f) / 0.2f ) );

				// 50-70%: new magazine pushed in
				if ( t > 0.5f && t < 0.7f )
				{
					float k = (t - 0.5f) / 0.2f;
					float shove = k < 0.7f ? Ease( k / 0.7f ) : 1 - Ease( (k - 0.7f) / 0.3f );
					pos += new Vector3( 0, 0, 1.4f * shove );
					ang += new Angles( -5 * shove, 0, 0 );
				}

				// 72-82%: charging handle
				if ( t > 0.72f && t < 0.82f )
				{
					float jerk = Bell( (t - 0.72f) / 0.1f );
					pos += new Vector3( -1.8f * jerk, 0, 0 );
					ang += new Angles( 3 * jerk, -3 * jerk, 0 );
				}
			}
		}
		else
		{
			tilt = _sinceReloadEnd < 0.25f ? 1 - Ease( _sinceReloadEnd / 0.25f ) : 0;
			if ( !IncrementalReload && ReloadDuration > 0 && _sinceReloadEnd < 0.25f )
			{
				float ran = (_sinceReload - _sinceReloadEnd) / ReloadDuration;
				if ( ran >= 0.95f ) tilt = 0;
			}
		}

		if ( tilt <= 0 ) return;
		pos += new Vector3( -1f, Sidearm ? 0.5f : 1.5f, -1.5f ) * tilt;
		ang += new Angles( Sidearm ? 14 : 8, Sidearm ? 0 : 12, roll ) * tilt;
	}

	void Deploy( ref Vector3 pos, ref Angles ang )
	{
		float duration = Math.Clamp( DeployDuration, 0.2f, 1.5f );
		if ( _sinceDeploy >= duration ) return;

		float down = 1 - Ease( _sinceDeploy / duration );
		pos += new Vector3( -4, 3, -12 ) * down;
		ang += new Angles( 45, 10, -25 ) * down;
	}

	static float Ease( float t )
	{
		t = Math.Clamp( t, 0, 1 );
		return t * t * (3 - 2 * t);
	}

	// Rises 0 -> 1 -> 0 over t in [0, 1].
	static float Bell( float t ) => MathF.Sin( Math.Clamp( t, 0, 1 ) * MathF.PI );
}
