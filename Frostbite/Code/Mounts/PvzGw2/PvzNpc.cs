using System;
using System.Linq;

namespace FrostbiteMounts.PvzGw2;

/// <summary>
/// A Plants vs. Zombies Garden Warfare 2 character driven on its native skeleton with its own ANT animations.
/// Plants and Zombies fight each other automatically; ranged classes fire team-coloured projectiles while melee
/// classes close in to strike.
/// </summary>
public sealed class PvzNpc : Component, Component.IDamageable
{
	[Property] public string DisplayName { get; set; } = "Peashooter";
	[Property] public string Team { get; set; } = "Plants";
	[Property] public string SkeletonPath { get; set; }
	[Property] public string AnimPrefix { get; set; }
	[Property] public string IdleClip { get; set; }
	[Property] public string MoveClip { get; set; }
	[Property] public string AttackClip { get; set; }

	[Property] public float MaxHealth { get; set; } = 125f;
	[Property] public float MoveSpeed { get; set; } = 165f;
	[Property] public float AttackRange { get; set; } = 750f;
	[Property] public float SightRange { get; set; } = 1600f;
	[Property] public float AttackDamage { get; set; } = 22f;
	[Property] public float AttackCooldown { get; set; } = 1.1f;
	[Property] public bool IsMelee { get; set; }
	[Property] public Color ProjectileColor { get; set; } = Color.Green;

	[Property] public SkinnedModelRenderer Renderer { get; set; }

	float _health;
	GameObject _target;
	GameObject _provokedBy;
	Vector3 _wanderGoal;
	TimeSince _sinceWander = 5;
	TimeSince _sinceAttack = 2;
	TimeSince _sinceScan = 1;
	TimeSince _sinceHit = 1;

	enum AnimState { Idle, Move, Attack }
	AnimState _state = AnimState.Idle;
	float _stateTime;
	float _attackAnimRemaining;

	Transform[] _pose;
	Transform[] _blendFrom;
	float _blend = 1f;
	const float BlendTime = 0.15f;

	NavMeshAgent _agent;

	protected override void OnStart()
	{
		_health = MaxHealth;
		Renderer ??= Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
		_agent = Components.Get<NavMeshAgent>();
		if ( _agent is not null ) _agent.MaxSpeed = MoveSpeed;
		_wanderGoal = WorldPosition;
		PvzNpcClips.Preload( AnimKey, SkeletonPath, AnimPrefix, IdleClip, MoveClip, AttackClip );
	}

	string AnimKey => $"{AnimPrefix}|{SkeletonPath}";

	protected override void OnUpdate()
	{
		if ( _health <= 0 ) return;

		if ( _sinceScan > 0.35f )
		{
			_sinceScan = 0;
			_target = FindTarget();
		}

		bool moving = false;
		if ( _target.IsValid() )
		{
			var delta = _target.WorldPosition - WorldPosition;
			var flat = delta.WithZ( 0 );
			float dist = flat.Length;

			if ( dist > 1f )
			{
				var desired = Rotation.LookAt( flat.Normal, Vector3.Up );
				WorldRotation = Rotation.Slerp( WorldRotation, desired, Math.Clamp( Time.Delta * 8f, 0f, 1f ) );
			}

			float stopDist = IsMelee ? Math.Max( AttackRange * 0.75f, 55f ) : AttackRange * 0.7f;
			if ( dist > stopDist )
			{
				MoveToward( _target.WorldPosition );
				moving = true;
			}
			else
			{
				StopMoving();
			}

			if ( dist <= AttackRange && _sinceAttack >= AttackCooldown )
			{
				_sinceAttack = 0;
				PerformAttack( _target );
			}
		}
		else
		{
			if ( _sinceWander > 4.5f )
			{
				_sinceWander = 0;
				var dir = new Vector3( Random.Shared.Float( -1, 1 ), Random.Shared.Float( -1, 1 ), 0 );
				if ( dir.LengthSquared > 0.01f ) _wanderGoal = WorldPosition + dir.Normal * Random.Shared.Float( 140f, 340f );
			}

			var toGoal = (_wanderGoal - WorldPosition).WithZ( 0 );
			if ( toGoal.Length > 36f )
			{
				WorldRotation = Rotation.Slerp( WorldRotation, Rotation.LookAt( toGoal.Normal, Vector3.Up ), Math.Clamp( Time.Delta * 5f, 0f, 1f ) );
				MoveToward( _wanderGoal, MoveSpeed * 0.6f );
				moving = true;
			}
			else
			{
				StopMoving();
			}
		}

		UpdateAnimation( moving );
		UpdateHitFlash();
	}

	void MoveToward( Vector3 destination, float? speed = null )
	{
		float spd = speed ?? MoveSpeed;
		if ( _agent is not null && Scene.NavMesh.IsEnabled )
		{
			_agent.MaxSpeed = spd;
			_agent.MoveTo( destination );
			return;
		}

		var step = (destination - WorldPosition).WithZ( 0 );
		if ( step.LengthSquared < 1f ) return;
		var next = WorldPosition + step.Normal * spd * Time.Delta;
		var tr = Scene.Trace.Ray( next + Vector3.Up * 64f, next - Vector3.Up * 128f )
			.IgnoreGameObjectHierarchy( GameObject )
			.RunAll()
			.FirstOrDefault( r => r.Hit && r.GameObject?.Components.Get<PvzNpc>( FindMode.EverythingInSelfAndAncestors ) is null );
		if ( tr.Hit ) next.z = tr.EndPosition.z;
		WorldPosition = next;
	}

	void StopMoving()
	{
		if ( _agent is not null && Scene.NavMesh.IsEnabled ) _agent.Stop();
	}

	GameObject FindTarget()
	{
		GameObject best = null;
		float bestDist = SightRange;

		foreach ( var other in Scene.GetAllComponents<PvzNpc>() )
		{
			if ( other == this || !other.IsValid() || other._health <= 0 ) continue;
			if ( string.Equals( other.Team, Team, StringComparison.OrdinalIgnoreCase ) ) continue;
			float d = (other.WorldPosition - WorldPosition).Length;
			if ( d < bestDist ) { bestDist = d; best = other.GameObject; }
		}

		if ( best is not null ) return best;

		if ( _provokedBy.IsValid() && (_provokedBy.WorldPosition - WorldPosition).Length <= SightRange )
			return _provokedBy;

		return null;
	}

	void PerformAttack( GameObject target )
	{
		var clips = PvzNpcClips.Get( AnimKey );
		_attackAnimRemaining = clips?.Attack is { } atk ? Math.Clamp( atk.Duration, 0.35f, 1.1f ) : 0.45f;
		SetState( AnimState.Attack );

		if ( IsMelee )
		{
			if ( target.Components.Get<Component.IDamageable>( FindMode.EverythingInSelfAndDescendants ) is { } dmg )
				dmg.OnDamage( new DamageInfo( AttackDamage, GameObject, GameObject ) );
			return;
		}

		var muzzle = MuzzlePosition( clips );
		var aim = target.WorldPosition + Vector3.Up * 44f;
		var dir = (aim - muzzle).Normal;
		PvzProjectile.Spawn( Scene, GameObject, Team, muzzle, dir, AttackDamage, ProjectileColor );
	}

	Vector3 MuzzlePosition( PvzNpcClips.ClipSet clips )
	{
		if ( clips is { MuzzleBone: >= 0 } && _pose is not null && clips.MuzzleBone < _pose.Length && Renderer is not null )
			return Renderer.WorldTransform.PointToWorld( _pose[clips.MuzzleBone].Position );
		return WorldPosition + Vector3.Up * 48f + WorldRotation.Forward * 28f;
	}

	void SetState( AnimState next )
	{
		if ( _state == next ) return;
		if ( _pose is not null )
		{
			_blendFrom ??= new Transform[_pose.Length];
			Array.Copy( _pose, _blendFrom, _pose.Length );
			_blend = 0f;
		}
		_state = next;
		_stateTime = 0f;
	}

	void UpdateAnimation( bool moving )
	{
		if ( _attackAnimRemaining > 0f )
		{
			_attackAnimRemaining -= Time.Delta;
			if ( _attackAnimRemaining <= 0f ) SetState( moving ? AnimState.Move : AnimState.Idle );
		}
		else
		{
			SetState( moving ? AnimState.Move : AnimState.Idle );
		}

		var clips = PvzNpcClips.Get( AnimKey );
		var sm = Renderer?.SceneModel;
		if ( clips is null || sm is null ) return;

		var clip = _state switch
		{
			AnimState.Attack => clips.Attack ?? clips.Idle ?? clips.Move,
			AnimState.Move => clips.Move ?? clips.Idle,
			_ => clips.Idle ?? clips.Move,
		};
		if ( clip is null ) return;

		int n = Math.Min( clips.BoneCount, Renderer.Model?.BoneCount ?? clips.BoneCount );
		if ( _pose is null || _pose.Length != n ) _pose = new Transform[n];

		_stateTime += Time.Delta;
		clip.Sample( _stateTime, _state != AnimState.Attack, _pose );

		if ( _blend < 1f && _blendFrom is not null && _blendFrom.Length == n )
		{
			_blend = Math.Min( 1f, _blend + Time.Delta / BlendTime );
			for ( int i = 0; i < n; i++ )
				_pose[i] = global::Transform.Lerp( _blendFrom[i], _pose[i], _blend, true );
		}

		for ( int i = 0; i < n; i++ )
			sm.SetBoneOverride( i, _pose[i] );
	}

	void UpdateHitFlash()
	{
		if ( Renderer is null ) return;
		float flash = _sinceHit < 0.12f ? 1f - _sinceHit / 0.12f : 0f;
		var tint = Color.Lerp( Color.White, new Color( 1f, 0.35f, 0.35f ), flash );
		foreach ( var r in Components.GetAll<SkinnedModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
			r.Tint = tint;
	}

	public void OnDamage( in DamageInfo damage )
	{
		if ( _health <= 0 ) return;
		_health -= damage.Damage;
		_sinceHit = 0;
		if ( damage.Attacker.IsValid() && damage.Attacker != GameObject )
			_provokedBy = damage.Attacker;
		if ( _health <= 0 )
			GameObject.Destroy();
	}
}

/// <summary>
/// A lightweight glowing projectile fired by ranged Garden Warfare 2 NPCs.
/// </summary>
public sealed class PvzProjectile : Component
{
	public GameObject Owner { get; set; }
	public string Team { get; set; }
	public Vector3 Velocity { get; set; }
	public float Damage { get; set; } = 20f;
	TimeSince _lived = 0;

	internal static void Spawn( Scene scene, GameObject owner, string team, Vector3 start, Vector3 direction, float damage, Color color )
	{
		var go = scene.CreateObject();
		go.Name = "PvzProjectile";
		go.WorldPosition = start;
		go.WorldScale = new Vector3( 0.22f );

		var mr = go.Components.Create<ModelRenderer>();
		mr.Model = Model.Sphere;
		mr.Tint = color;

		var light = go.Components.Create<PointLight>();
		light.LightColor = color;
		light.Radius = 90f;

		var proj = go.Components.Create<PvzProjectile>();
		proj.Owner = owner;
		proj.Team = team;
		proj.Velocity = direction * 1150f;
		proj.Damage = damage;
	}

	protected override void OnUpdate()
	{
		if ( _lived > 3.5f ) { GameObject.Destroy(); return; }
		var next = WorldPosition + Velocity * Time.Delta;
		var tr = Scene.Trace.Ray( WorldPosition, next ).Size( 6f ).IgnoreGameObjectHierarchy( Owner ).Run();
		if ( tr.Hit )
		{
			if ( tr.GameObject is { } hit )
			{
				var npc = hit.Components.Get<PvzNpc>( FindMode.EverythingInSelfAndAncestors );
				if ( npc is null || !string.Equals( npc.Team, Team, StringComparison.OrdinalIgnoreCase ) )
				{
					if ( hit.Components.Get<Component.IDamageable>( FindMode.EverythingInSelfAndAncestors ) is { } dmg )
						dmg.OnDamage( new DamageInfo( Damage, Owner, GameObject ) );
				}
			}
			GameObject.Destroy();
			return;
		}
		WorldPosition = next;
	}
}
