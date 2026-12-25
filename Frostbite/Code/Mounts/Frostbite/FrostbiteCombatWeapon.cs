using System;

namespace FrostbiteMounts;

/// <summary>
/// A mounted gun that aims down its sights.
/// </summary>
[Title( "Frostbite Combat Weapon" ), Category( "Frostbite" ), Icon( "track_changes" )]
public partial class FrostbiteCombatWeapon : BaseCombatWeapon
{
	/// <summary>
	/// Multiplies the tangent of half the field of view while aiming (1: the gun can't aim).
	/// </summary>
	[Property, Group( "Aim" )] public float AimFovScale { get; set; } = 1;
	[Property, Group( "Aim" )] public float AimFovInTime { get; set; } = 0.15f;
	[Property, Group( "Aim" )] public float AimFovOutTime { get; set; } = 0.25f;
	/// <summary>
	/// The vertical field of view, in degrees, the view model is drawn as if seen through, at the hip and aimed; 0 draws it
	/// through the camera's.
	/// </summary>
	[Property, Group( "Aim" )] public float HipViewModelFov { get; set; }
	[Property, Group( "Aim" )] public float AimViewModelFov { get; set; }
	/// <summary>
	/// Spread cone multiplier while aiming: the aimed cone over the hip cone.
	/// </summary>
	[Property, Group( "Aim" )] public float AimSpreadScale { get; set; } = 1;
	[Property, Group( "Aim" )] public float AimLookScale { get; set; } = 1;
	/// <summary>
	/// A scope only looked through: zoomed all the way in, the view model is put away and this reticle drawn over the view.
	/// </summary>
	[Property, Group( "Aim" )] public Texture ScopeReticle { get; set; }

	/// <summary>
	/// Each shot launches a FrostbiteProjectile instead of a bullet volley.
	/// </summary>
	[Property, Group( "Projectile" )] public bool FiresProjectile { get; set; }
	[Property, Group( "Projectile" ), ShowIf( nameof( FiresProjectile ), true )] public ProjectileConfig Projectile { get; set; }
	[Property, Group( "Projectile" ), ShowIf( nameof( FiresProjectile ), true )] public Model ProjectileModel { get; set; }
	/// <summary>
	/// Rounds each shot launches, each in its own direction within the spread.
	/// </summary>
	[Property, Group( "Projectile" ), ShowIf( nameof( FiresProjectile ), true )] public int ProjectilesPerShot { get; set; } = 1;
	/// <summary>
	/// Draws each round as a bolt of light.
	/// </summary>
	[Property, Group( "Projectile" ), ShowIf( nameof( FiresProjectile ), true )] public BoltLook Bolt { get; set; }
	/// <summary>
	/// Seconds from the attack to the round leaving the hand, for things wound up and thrown.
	/// </summary>
	[Property, Group( "Projectile" ), ShowIf( nameof( FiresProjectile ), true )] public float ReleaseDelay { get; set; }
	/// <summary>
	/// Seconds the whole throw takes: no other attack or reload starts until it ends.
	/// </summary>
	[Property, Group( "Projectile" ), ShowIf( nameof( FiresProjectile ), true )] public float ThrowDuration { get; set; }

	/// <summary>
	/// The material its rounds hit with, in a level's material grid (-1: none).
	/// </summary>
	[Property] public int Material { get; set; } = -1;

	/// <summary>
	/// The material of what dealt a hit: a blast's own, the weapon's it names, else the attacker's weapon in hand's. -1 if unknown.
	/// </summary>
	public static int MaterialOf( in DamageInfo damage )
	{
		if ( damage.Weapon?.Components.Get<FrostbiteBlast>() is { Material: >= 0 } blast ) return blast.Material;
		var weapon = damage.Weapon?.Components.Get<FrostbiteCombatWeapon>()
			?? damage.Attacker?.Components.Get<FrostbiteCombatWeapon>( FindMode.EnabledInSelfAndDescendants );
		return weapon?.Material ?? -1;
	}

	public bool CanAim => AimFovScale < 0.999f;

	// Synced so the host's shot trace narrows the cone too.
	[Sync] public bool IsAiming { get; set; }

	float _fovBlend;
	FrostbiteWeaponModel _model;
	bool Scoped => ScopeReticle is not null && IsAiming && _fovBlend >= 0.999f && Owner is { ThirdPerson: false };
	PlayerController _slowed;
	float _slowedFrom;

	// Packs set off by their thrower go off on the secondary attack.
	public override bool CanSecondaryAttack() => FiresProjectile && Projectile.Remote && !Throwing;

	TimeSince _sinceThrow = float.MaxValue;
	bool Throwing => _sinceThrow < ThrowDuration;

	public override bool CanPrimaryAttack() => !Throwing && base.CanPrimaryAttack();
	public override bool CanReload() => !Throwing && base.CanReload();

	public override void SecondaryAttack() => Detonate( Attacker );

	[Rpc.Host]
	void Detonate( GameObject attacker )
	{
		if ( !Rpc.Caller.IsHost && Rpc.Caller != Network.Owner ) return;
		FrostbiteProjectile.Detonate( attacker, this );
	}

	// Thrown things leave the hand a little above the aim, as an arm throws.
	const float ThrowLift = 0.15f;

	// How far off the third person camera's aim point is looked for, and how far past the muzzle it must be.
	const float AimPointReach = 20000;
	const float AimPointNearest = 16;

	protected override void OnControl()
	{
		base.OnControl();

		bool wants = CanAim && Input.Down( "attack2" ) && !IsReloading;
		if ( wants != IsAiming ) IsAiming = wants;
		UpdateLean();
		ControlFireMode();

		if ( ViewModel.IsValid() && ViewModel.Components.Get<FrostbiteWeaponModel>( FindMode.EverythingInSelfAndDescendants ) is { } model )
		{
			_model = model;
			model.Weapon = this;
			model.SetAiming( IsAiming );
			model.PeekHint = WantedPeekHint();
		}

		UpdateLookSpeed();
	}

	void UpdateLookSpeed()
	{
		var owner = Owner;
		bool slow = IsAiming && owner.IsValid() && MathF.Abs( AimLookScale - 1 ) > 0.001f;
		if ( slow && _slowed is null )
		{
			_slowed = owner;
			_slowedFrom = owner.LookSensitivity;
			owner.LookSensitivity = _slowedFrom * AimLookScale;
		}
		else if ( !slow ) RestoreLookSpeed();
	}

	void RestoreLookSpeed()
	{
		if ( _slowed is null ) return;
		if ( _slowed.IsValid() ) _slowed.LookSensitivity = _slowedFrom;
		_slowed = null;
	}

	void StopAiming()
	{
		if ( !IsProxy )
		{
			IsAiming = false;
			Lean = 0;
			Peek = 0;
		}
		_fovBlend = 0;
		if ( _model.IsValid() ) _model.ScopeView = false;
		RestoreLookSpeed();
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		StopAiming();
	}

	protected override void OnHolstered()
	{
		base.OnHolstered();
		StopAiming();
		StopBurst();
	}

	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		var owner = Owner;
		if ( CanAim && owner.IsValid() && (!owner.ThirdPerson || GetComponent<FrostbiteShoulderCamera>() is { Showing: true }) )
		{
			float time = IsAiming ? AimFovInTime : AimFovOutTime;
			_fovBlend = time <= 0 ? (IsAiming ? 1 : 0) : Math.Clamp( _fovBlend + (IsAiming ? 1 : -1) * Time.Delta / time, 0, 1 );

			float k = MathX.Lerp( 1, AimFovScale, _fovBlend * _fovBlend * (3 - 2 * _fovBlend) );
			float half = view.FieldOfView.DegreeToRadian() * 0.5f;
			view.FieldOfView = (MathF.Atan( MathF.Tan( half ) * k ) * 2).RadianToDegree();
		}
		else _fovBlend = 0;
		if ( owner.IsValid() && !owner.ThirdPerson ) ApplyLean( ref view );
		if ( _model.IsValid() ) _model.ScopeView = Scoped && owner.IsValid() && !owner.ThirdPerson;
		if ( owner.IsValid() && !owner.ThirdPerson ) ApplyViewModelLens( camera, view.FieldOfView );

		base.ModifyCamera( camera, ref view );
	}

	// Draws the view model as through its own field of view: stretching it across the view by the ratio of the tangents
	// matches its projection to that field of view's while keeping its depth.
	void ApplyViewModelLens( CameraComponent camera, float fov )
	{
		if ( HipViewModelFov <= 0 || !ViewModel.IsValid() ) return;
		float half = MathF.Tan( fov.DegreeToRadian() * 0.5f );
		if ( camera.FovAxis == CameraComponent.Axis.Horizontal && Screen.Height > 0 ) half *= Screen.Height / Screen.Width;

		float aimed = AimViewModelFov > 0 ? AimViewModelFov : HipViewModelFov;
		float own = MathX.Lerp( HipViewModelFov, aimed, _fovBlend * _fovBlend * (3 - 2 * _fovBlend) );
		float k = Math.Clamp( half / MathF.Tan( own.DegreeToRadian() * 0.5f ), 0.25f, 4 );
		ViewModel.WorldScale = new Vector3( 1, k, k ); // x is the view's forward
	}

	public override Vector2 CurrentSpread => base.CurrentSpread * (IsAiming ? AimSpreadScale : 1);

	public override void PrimaryAttack()
	{
		if ( !FiresProjectile )
		{
			FireRound();
			return;
		}

		if ( !TakePrimaryAmmo( 1 ) )
		{
			DryFire();
			return;
		}

		ShootEffects();
		_sinceThrow = 0;

		if ( ReleaseDelay > 0 ) ReleaseLater();
		else Release();
	}

	async void ReleaseLater()
	{
		await Task.DelaySeconds( ReleaseDelay );
		if ( IsValid && Active ) Release();
	}

	void Release()
	{
		for ( int i = 0; i < Math.Max( 1, ProjectilesPerShot ); i++ ) ReleaseOne();
	}

	void ReleaseOne()
	{
		var ray = AimRay;
		var spread = CurrentSpread;
		float angle = Game.Random.Float( 0, MathF.PI * 2 ), r = MathF.Sqrt( Game.Random.Float( 0, 1 ) );
		var start = GetMuzzleTransform().Position;
		var eye = ray.Position;
		var aim = ray.Forward;

		// The third person camera stands apart from the gun: what's thrown follows its direction, but a shot goes where it looks.
		if ( Owner is { ThirdPerson: true } owner )
		{
			eye = owner.EyePosition;
			if ( Projectile.Fuse <= 0 && !Projectile.Pack ) aim = TowardsAimPoint( ray, eye, start );
		}
		var direction = (Rotation.LookAt( aim ) * Rotation.From( MathF.Sin( angle ) * r * spread.y * 0.5f, MathF.Cos( angle ) * r * spread.x * 0.5f, 0 )).Forward;

		// A first person barrel can poke through cover: start from the eye if the way to the muzzle is blocked.
		var clear = Scene.Trace.Ray( eye, start ).Radius( 2 )
			.IgnoreGameObjectHierarchy( GameObject.Root )
			.WithoutTags( "projectile", "trigger" )
			.Run();
		if ( clear.Hit ) start = eye;
		if ( Projectile.Fuse > 0 || Projectile.Pack ) direction = (direction + Vector3.Up * ThrowLift).Normal;

		LaunchProjectile( start, direction, Attacker );
	}

	// The way from the muzzle to what the camera looks at, past anything between the camera and the player.
	Vector3 TowardsAimPoint( Ray ray, Vector3 eye, Vector3 muzzle )
	{
		var from = ray.Position + ray.Forward * MathF.Max( Vector3.Dot( eye - ray.Position, ray.Forward ), 0 );
		var sight = Scene.Trace.Ray( from, from + ray.Forward * AimPointReach )
			.IgnoreGameObjectHierarchy( GameObject.Root )
			.WithoutTags( "projectile", "trigger" )
			.UseHitboxes()
			.Run();
		// Right up against something the muzzle is already level with it, or past it.
		var way = sight.EndPosition - muzzle;
		return Vector3.Dot( way, ray.Forward ) > AimPointNearest ? way.Normal : ray.Forward;
	}

	[Rpc.Host]
	void LaunchProjectile( Vector3 start, Vector3 direction, GameObject attacker )
	{
		if ( !Rpc.Caller.IsHost && Rpc.Caller != Network.Owner ) return;

		var go = new GameObject( false, $"{DisplayName} round" ) { NetworkMode = NetworkMode.Object };
		go.WorldPosition = start;
		go.WorldRotation = Rotation.LookAt( direction );

		if ( ProjectileModel.IsValid() )
		{
			var model = new GameObject( go, true, "model" );
			model.AddComponent<ModelRenderer>().Model = ProjectileModel;
		}

		if ( Bolt.Shown ) go.AddComponent<FrostbiteBolt>().Look = Bolt;

		var projectile = go.AddComponent<FrostbiteProjectile>();
		projectile.Config = Projectile;
		projectile.Velocity = direction * Projectile.Speed;
		projectile.Attacker = attacker;
		projectile.Weapon = this;
		projectile.IgnoreRoot = GameObject.Root;

		go.Enabled = true;
		go.NetworkSpawn();
	}

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		if ( IsAiming )
		{
			if ( Scoped ) DrawScope( painter, crosshair );
			return;
		}
		// A game HUD draws its own crosshair.
		if ( GetComponent<FrostbiteHud>() is { Showing: true } ) return;
		base.DrawHud( painter, crosshair );
	}

	void DrawScope( Painter painter, Vector2 center )
	{
		var bounds = painter.Bounds;
		float radius = bounds.Height * 0.5f;
		float far = new Vector2( bounds.Width, bounds.Height ).Length;

		painter.Fill = Color.Black;
		painter.Ring( center, radius, far );
		painter.Texture( ScopeReticle, new Rect( center - radius, new Vector2( radius * 2 ) ), Color.White );
	}
}
