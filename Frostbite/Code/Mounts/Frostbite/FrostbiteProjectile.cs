using System;

namespace FrostbiteMounts;

public struct ProjectileConfig
{
	// Launch speed, in inches per second.
	public float Speed { get; set; }
	// A rocket's top speed under its engine, in inches per second (0: no engine, the round just coasts).
	public float MaxSpeed { get; set; }
	// A rocket's engine push, in inches per second squared (0 with a top speed: it's at top speed at once).
	public float Acceleration { get; set; }
	// Pull along up, in inches per second squared: negative falls.
	public float Gravity { get; set; }
	// Seconds before it's gone without hitting anything (0: until it lands).
	public float Lifetime { get; set; }
	// Seconds in flight before it can explode: a round that hits sooner is a dud.
	public float ArmTime { get; set; }
	public float Damage { get; set; }
	// The explosion's damage at its heart, and how far it reaches in inches.
	public float BlastDamage { get; set; }
	public float BlastRadius { get; set; }
	public float BlastForce { get; set; }
	// What the explosion hits with, in a level's material grid (-1: not known).
	public int BlastMaterial { get; set; } = -1;

	public ProjectileConfig() { }

	// A thrown grenade goes off this many seconds after the throw, wherever it is (0: when it hits).
	public float Fuse { get; set; }
	// The share of its speed a grenade keeps off a bounce (0: it hits).
	public float Bounce { get; set; }
	// An explosive pack: it lands, or sticks where it hits, and waits to be set off.
	public bool Pack { get; set; }
	public bool Sticks { get; set; }
	// How many one thrower can have out; placing another takes the oldest away (0: any).
	public int MaxCount { get; set; }
	// Set off by its thrower's weapon.
	public bool Remote { get; set; }
	// Set off by a player or NPC moving faster than TriggerSpeed (inches per second) within TriggerRadius (inches) in front of it,
	// inside a cone TriggerAngle degrees wide (0: all round), once it has been down TriggerDelay seconds.
	public float TriggerRadius { get; set; }
	public float TriggerAngle { get; set; }
	public float TriggerDelay { get; set; }
	public float TriggerSpeed { get; set; }

	public readonly bool Explodes => BlastDamage > 0 && BlastRadius > 0;
}

/// <summary>
/// A launcher's grenade or rocket in flight, a thrown grenade, or an explosive pack (C4, a claymore) thrown and waiting.
/// </summary>
[Title( "Frostbite Projectile" ), Category( "Frostbite" ), Icon( "rocket_launch" )]
public sealed class FrostbiteProjectile : Component
{
	const string ExplosionPrefab = "/prefabs/engine/explosion_med.prefab";
	const float MaxFlight = 30;

	[Property] public ProjectileConfig Config { get; set; }
	[Sync( SyncFlags.FromHost )] public Vector3 Velocity { get; set; }
	public GameObject Attacker { get; set; }
	public BaseCombatWeapon Weapon { get; set; }
	// Never hit, usually the shooter.
	public GameObject IgnoreRoot { get; set; }

	TimeSince _age;
	bool _done;
	// A grenade at rest, or a pack down where it landed.
	bool _down;
	TimeSince _sinceDown;

	// Each thrower's packs out, oldest first.
	static readonly List<FrostbiteProjectile> Packs = new();

	protected override void OnEnabled()
	{
		_age = 0;
		Tags.Add( "projectile" );
		if ( Config.Pack ) Place();
	}

	protected override void OnDisabled()
	{
		Packs.Remove( this );
	}

	// Count this pack against its thrower's, taking their oldest away past the most they may have out.
	void Place()
	{
		Packs.RemoveAll( p => !p.IsValid() );
		if ( !Networking.IsHost ) return;
		var mine = Packs.Where( p => p.Attacker == Attacker && p.Weapon == Weapon ).ToList();
		if ( Config.MaxCount > 0 )
			foreach ( var old in mine.Take( Math.Max( 0, mine.Count - Config.MaxCount + 1 ) ) )
				old.GameObject.Destroy();
		Packs.Add( this );
	}

	/// <summary>Sets off the packs this attacker threw with this weapon. Host only.</summary>
	public static int Detonate( GameObject attacker, BaseCombatWeapon weapon )
	{
		var mine = Packs.Where( p => p.IsValid() && p.Attacker == attacker && p.Weapon == weapon && p.Config.Remote ).ToList();
		foreach ( var pack in mine ) pack.Explode();
		return mine.Count;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || _done ) return;

		var config = Config;
		if ( config.Fuse > 0 && _age >= config.Fuse )
		{
			Explode();
			return;
		}
		if ( _down )
		{
			if ( config.Pack && config.TriggerRadius > 0 && _sinceDown >= config.TriggerDelay && SomeoneInFront( config ) ) Explode();
			return;
		}

		if ( (!config.Pack && config.Fuse <= 0 && (_age > MaxFlight || (config.Lifetime > 0 && _age > config.Lifetime))) || WorldPosition.z < -32768 )
		{
			_done = true;
			GameObject.Destroy();
			return;
		}

		float dt = Time.Delta;
		var velocity = Velocity;

		if ( config.MaxSpeed > 0 )
		{
			float speed = velocity.Length;
			if ( speed < config.MaxSpeed )
			{
				float next = config.Acceleration > 0 ? MathF.Min( config.MaxSpeed, speed + config.Acceleration * dt ) : config.MaxSpeed;
				velocity = (speed > 0.01f ? velocity / speed : WorldRotation.Forward) * next;
			}
		}

		var fall = Vector3.Up * (config.Gravity * dt);
		var start = WorldPosition;
		var end = start + (velocity + fall * 0.5f) * dt;
		velocity += fall;
		Velocity = velocity;

		var trace = Scene.Trace.Ray( start, end ).Radius( 2 )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "projectile", "trigger" )
			.UseHitboxes();
		if ( IgnoreRoot.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( IgnoreRoot );
		var tr = trace.Run();

		WorldPosition = tr.EndPosition;
		if ( velocity.LengthSquared > 1 ) WorldRotation = Rotation.LookAt( velocity );

		if ( !tr.Hit ) return;
		if ( config.Pack ) Land( tr );
		else if ( config.Bounce > 0 ) BounceOff( tr );
		else Hit( tr );
	}

	// Off what it hit, losing speed; at rest once it barely moves on something it can lie on.
	void BounceOff( SceneTraceResult tr )
	{
		var velocity = Velocity;
		var normal = tr.Normal;
		velocity = (velocity - 2 * Vector3.Dot( velocity, normal ) * normal) * Config.Bounce;
		WorldPosition = tr.EndPosition + normal * 0.5f;
		Velocity = velocity;
		if ( velocity.Length < RestSpeed && normal.z > 0.7f ) LieDown( tr );
	}

	// A pack sticks to what it hits; one that doesn't lies on the ground, facing the way it was thrown.
	void Land( SceneTraceResult tr )
	{
		if ( !Config.Sticks && tr.Normal.z < 0.7f )
		{
			BounceOffWall( tr );
			return;
		}
		var along = Velocity.WithZ( 0 );
		var up = tr.Normal;
		var forward = (along - Vector3.Dot( along, up ) * up) is { LengthSquared: > 0.01f } flat ? flat.Normal : Vector3.Cross( up, Vector3.Right ).Normal;
		WorldPosition = tr.EndPosition;
		WorldRotation = Rotation.LookAt( forward, up );
		LieDown( tr );
	}

	void BounceOffWall( SceneTraceResult tr )
	{
		var velocity = Velocity;
		Velocity = (velocity - 2 * Vector3.Dot( velocity, tr.Normal ) * tr.Normal) * 0.3f;
		WorldPosition = tr.EndPosition + tr.Normal * 0.5f;
	}

	void LieDown( SceneTraceResult tr )
	{
		Velocity = Vector3.Zero;
		_down = true;
		_sinceDown = 0;
		// Carried along on what moves.
		if ( tr.GameObject.IsValid() && tr.Body is { BodyType: not PhysicsBodyType.Static } ) GameObject.SetParent( tr.GameObject, true );
	}

	const float RestSpeed = 20;

	// A player or NPC moving fast enough through the cone in front of it.
	bool SomeoneInFront( ProjectileConfig config )
	{
		var at = WorldPosition;
		float cos = config.TriggerAngle > 0 ? MathF.Cos( (config.TriggerAngle * 0.5f).DegreeToRadian() ) : -1;
		foreach ( var body in Scene.FindInPhysics( new Sphere( at, config.TriggerRadius ) ) )
		{
			var root = body.Root;
			if ( root == Attacker?.Root ) continue;
			Vector3? velocity = root.Components.Get<PlayerController>() is { } player ? player.Velocity
				: root.Components.Get<Sandbox.Npcs.BaseNpc>() is not null ? root.Components.Get<NavMeshAgent>()?.Velocity ?? Vector3.Zero
				: null;
			if ( velocity is not { } v || v.Length < config.TriggerSpeed ) continue;
			var toward = (root.WorldPosition + Vector3.Up * 32 - at).Normal;
			if ( Vector3.Dot( toward, WorldRotation.Forward ) >= cos ) return true;
		}
		return false;
	}

	void Hit( SceneTraceResult tr )
	{
		_done = true;
		var config = Config;

		if ( config.Damage > 0 && tr.GameObject.IsValid() && tr.GameObject.Components.GetInAncestorsOrSelf<IDamageable>() is { } target )
		{
			target.OnDamage( new DamageInfo
			{
				Damage = config.Damage,
				Attacker = Attacker,
				Weapon = Weapon?.GameObject,
				Position = tr.HitPosition,
				Origin = tr.StartPosition,
				Normal = tr.Normal,
				Hitbox = tr.Hitbox,
			} );
		}

		if ( config.Explodes && _age >= config.ArmTime )
			Explode( tr.HitPosition + tr.Normal * 2, config );

		GameObject.Destroy();
	}

	void Explode()
	{
		if ( _done ) return;
		_done = true;
		Explode( WorldPosition + WorldRotation.Up * 2, Config );
		GameObject.Destroy();
	}

	void Explode( Vector3 position, ProjectileConfig config )
	{
		var prefab = ResourceLibrary.Get<PrefabFile>( ExplosionPrefab );
		if ( prefab is null ) { Log.Warning( $"Frostbite: no {ExplosionPrefab}" ); return; }

		var go = GameObject.Clone( prefab, new CloneConfig { Transform = new Transform( position, WorldRotation ), StartEnabled = false } );
		if ( !go.IsValid() ) return;

		foreach ( var blast in go.Components.GetAll<RadiusDamage>( FindMode.EverythingInSelfAndDescendants ) )
		{
			blast.Radius = config.BlastRadius;
			blast.DamageAmount = config.BlastDamage;
			blast.PhysicsForceScale = config.BlastForce;
			blast.Attacker = Attacker.IsValid() ? Attacker : go;
			blast.GameObject.AddComponent<FrostbiteBlast>().Material = config.BlastMaterial;
		}

		go.Enabled = true;
		go.NetworkSpawn( true, null );
	}
}
