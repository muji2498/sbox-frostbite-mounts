using System;

namespace FrostbiteMounts.Bf4;

/// <summary>
/// Builds the prefabs for one Battlefield 4 gun.
/// </summary>
sealed class WeaponPrefab( Bf4WeaponInfo info, WeaponPrefab.Kind kind ) : ResourceLoader<Mount>
{
	public enum Kind { Pickup, WorldModel, ViewModel }

	public Bf4WeaponInfo Info { get; } = info;

	PrefabFile _prefab;

	public static string PickupPath( Bf4WeaponInfo w ) => $"entities/weapons/bf4_{w.Id}.prefab";
	public static string WorldModelPath( Bf4WeaponInfo w ) => $"weapons/bf4/{w.Id}_wm.prefab";
	public static string ViewModelPath( Bf4WeaponInfo w ) => $"weapons/bf4/{w.Id}_vm.prefab";

	string ModelPath => $"mount://{Host.Ident}/{GunModelLoader.ModelName( Info )}.vmdl";

	bool IsSidearm => Info.Category == "pistol";
	bool IsLauncher => Info.Category == "launcher";

	protected override object Load()
	{
		var model = Model.Load( ModelPath );
		var muzzle = GunMesh.Muzzle( Host.Database, Info.Mesh3p, Info.Parts1p, p => p.Mesh3p ?? p.Mesh );

		GameObject worldPrefab = null, viewPrefab = null;
		if ( kind == Kind.Pickup )
		{
			worldPrefab = GameObject.GetPrefab( $"mount://{Host.Ident}/{WorldModelPath( Info )}" );
			viewPrefab = GameObject.GetPrefab( $"mount://{Host.Ident}/{ViewModelPath( Info )}" );
		}

		var builder = new PrefabBuilder().WithName( Path )
			.WithMetadata( "Title", Info.Title )
			.WithMetadata( "Group", Host.Title )
			.WithMetadata( "PreviewModel", ModelPath );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;

			switch ( kind )
			{
				case Kind.Pickup: BuildPickup( model, muzzle, worldPrefab, viewPrefab ); break;
				case Kind.WorldModel: BuildModel( model, muzzle, $"{Info.Id}_wm", -GripPoint( model ), viewModel: false ); break;
				case Kind.ViewModel: BuildViewModel( model, muzzle ); break;
			}
		}

		return _prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		if ( _prefab is not null ) PrefabBuilder.Destroy( _prefab );
		_prefab = null;
		base.Shutdown();
	}

	void BuildPickup( Model model, Vector3 muzzle, GameObject worldPrefab, GameObject viewPrefab )
	{
		var root = new GameObject( true, Info.Title ) { NetworkMode = NetworkMode.Object };
		root.Tags.Add( "removable" );

		var weapon = root.AddComponent<FrostbiteCombatWeapon>();
		Configure( weapon );
		ConfigureAim( weapon );
		ConfigureProjectile( weapon );
		// Only bullets: a launcher's blast is the explosion's, not its round's.
		if ( Info.Projectile is null ) weapon.Material = Info.Material;
		ConfigureHud( root.AddComponent<FrostbiteHud>() );
		weapon.WorldModelPrefab = worldPrefab;
		weapon.ViewModelPrefab = viewPrefab;

		if ( Audio is { Sounds: { } sounds } )
		{
			var sfx = root.AddComponent<FrostbiteWeaponSounds>();
			if ( sounds.Fire is not null ) sfx.Fire = SoundUrl( "fire" );
			if ( sounds.DryFire is not null ) sfx.DryFire = SoundUrl( "dryfire" );
		}

		root.AddComponent<ModelCollider>().Model = model;
		root.AddComponent<Rigidbody>();

		var standalone = new GameObject( root, true, "standalone_wm" );
		BuildModelOn( standalone, model, muzzle, Vector3.Zero, viewModel: false );
		root.AddComponent<FrostbiteDroppedModel>().Dropped = standalone;

		FrostbiteWeapons.AddThumbnailCamera( root, model, muzzle );
	}

	void BuildModel( Model model, Vector3 muzzle, string name, Vector3 offset, bool viewModel )
	{
		var root = new GameObject( true, name );
		BuildModelOn( root, model, muzzle, offset, viewModel );
	}

	void BuildModelOn( GameObject go, Model model, Vector3 muzzle, Vector3 offset, bool viewModel )
	{
		var eject = FrostbiteWeapons.EjectPosition( model, muzzle );
		var weaponModel = FrostbiteWeapons.AddWeaponModel( go, model, muzzle, eject, offset, viewModel, Motion(), brass: !IsLauncher );
		if ( viewModel ) { SetRecoil( weaponModel ); SetSounds( weaponModel ); return; }

		weaponModel.Renderer.UseAnimGraph = false;
		weaponModel.UseClips = true;
	}

	// The game's own arms and gun on the camera; falls back to the bare 3p gun, procedurally animated, if the rig can't be built.
	void BuildViewModel( Model model, Vector3 muzzle )
	{
		var arms = Info.Mesh1p is null ? null : Model.Load( $"mount://{Host.Ident}/{ViewModelLoader.ModelName( Info )}.vmdl" );
		if ( arms is null || arms.IsError || arms.BoneCount == 0 )
		{
			BuildModel( model, muzzle, $"{Info.Id}_vm", ViewOffset(), viewModel: true );
			return;
		}

		var gunMuzzle = GunMesh.Muzzle( Host.Database, Info.Mesh1p, Info.Parts1p, p => p.Mesh );
		var eject = FrostbiteWeapons.EjectPosition( model, gunMuzzle );

		var root = new GameObject( true, $"{Info.Id}_vm" );
		var weaponModel = FrostbiteWeapons.AddWeaponModel( root, arms, gunMuzzle, eject, Vector3.Zero, viewModel: true, Motion(), brass: !IsLauncher );
		weaponModel.Renderer.UseAnimGraph = false;
		weaponModel.UseClips = true;
		SetRecoil( weaponModel );
		SetSounds( weaponModel );
		weaponModel.FollowBone = "Wep_Root";
		weaponModel.MuzzleOffset = gunMuzzle;
		weaponModel.EjectOffset = eject;
		// Sway and kick turn around the hands rather than the eye.
		weaponModel.RotationCenter = new Vector3( 12, -3, -5 );
	}

	// The gun model's origin is its Wep_Root, at the back of the receiver.
	static Vector3 GripPoint( Model model )
	{
		if ( model is null || model.IsError || !model.Bones.HasBone( "Wep_Trigger" ) ) return Vector3.Zero;
		return model.GetBoneTransform( "Wep_Trigger" ).Position + HandFromTrigger;
	}

	static readonly Vector3 HandFromTrigger = new( -1.5f, 0, -2.5f );
	WeaponAudio Audio => Info.FireSound is null ? null : WeaponAudio.Get( Host.Database, Info );

	string SoundUrl( string key ) => $"mount://{Host.Ident}/{WeaponAudio.SoundPath( Info, key )}";

	void SetSounds( FrostbiteWeaponModel weaponModel )
	{
		if ( Audio is not { } audio ) return;
		if ( audio.Sounds?.Deploy is not null ) weaponModel.DeploySoundPath = SoundUrl( "deploy" );
		foreach ( var clip in audio.Clips.Keys )
			weaponModel.ClipSounds.Add( $"{clip}={SoundUrl( WeaponAudio.ClipKey( clip ) )}" );
	}

	// The gun's camera kick; guns with no recoil data get a heavy shove.
	void SetRecoil( FrostbiteWeaponModel weaponModel )
	{
		float up = Info.RecoilUp;
		if ( up <= 0 && Info.RecoilSideMin == 0 && Info.RecoilSideMax == 0 && Info.Category == "sniper" ) up = 1.5f;
		weaponModel.RecoilUp = up;
		weaponModel.RecoilSideMin = Info.RecoilSideMin;
		weaponModel.RecoilSideMax = Info.RecoilSideMax;
		weaponModel.RecoilMax = Info.RecoilMax;
		weaponModel.RecoilDecrease = Info.RecoilDecrease;
		weaponModel.FirstShotRecoil = Info.FirstShotRecoil;

		weaponModel.AimRecoilUp = Info.AimRecoilUp > 0 ? Info.AimRecoilUp : up;
		weaponModel.AimRecoilSideMin = Info.AimRecoilSideMin;
		weaponModel.AimRecoilSideMax = Info.AimRecoilSideMax;
		weaponModel.AimRecoilMax = Info.AimRecoilMax >= 0 ? Info.AimRecoilMax : Info.RecoilMax;
		weaponModel.AimRecoilDecrease = Info.AimRecoilDecrease >= 0 ? Info.AimRecoilDecrease : Info.RecoilDecrease;
		weaponModel.AimInDuration = Info.AimInTime;
		weaponModel.AimOutDuration = Info.AimOutTime;
	}

	// Aiming down sights: the zoom is a ratio of view tangents.
	// The soldier's status (ammo, health, fire mode) from the game's HUD, and a crosshair from its pieces.
	// The status has layouts for on foot and in a vehicle, and for with and without the squad engage indicator.
	void ConfigureHud( FrostbiteHud hud )
	{
		hud.Mount = Host.Ident;
		hud.Widget = "ui/cppscreens/hudscreenroot";
		// The HUD screen says how the HUD is laid out and the camera its tilted panels are seen from.
		if ( Host.Database.GetPartition( "ui/cppscreens/hudscreen" )?.Root is { } screen )
		{
			hud.DesignHeight = screen.Get( "ScreenLayoutHeight", 720f );
			hud.FieldOfView = screen.Get( "FieldOfView", 0f );
		}
		hud.Show = new() { "SoldierStatusWidget" };
		hud.HiddenLayers = new() { "InVehicle", "OnFoot#2", "OnFoot#3" };
		hud.Hidden = new() { "EngageBox", "SpottingAvailableIcon" };
		hud.Texts = new() { "Ammo=clip", "AmmoClip=reserve", "SoldierHealth=health", "FireMode=firemode", "GrenadeT=\"-\"" };
		hud.ShownWhen = new() { "ReloadHint=reload", "ReloadButton=reload", "OutOfAmmo=empty" };
		// The reload hint blinks, beside the key reload is bound to in a frame: the game draws both in code, the key in the
		// slot its status widget leaves for it.
		hud.Flashing = new() { "ReloadHint", "ReloadButton" };
		hud.Keys = new() { "ReloadButton=Reload" };
		hud.KeyTextStyle = "ReloadHint";
		// The status widget's own data says how its numbers pulse and how far its reload area opens above the panel.
		if ( Host.Database.GetPartition( "ui/elements/widgets/soldierstatuswidget" )?.Root?.GetObject( "Object" ) is { } status )
		{
			float ammoTime = status.Get( "AmmoAnimationDuration", 0.5f ), ammoScale = status.Get( "AmmoAnimationTargetScale", 1.25f );
			hud.Pulses = new()
			{
				new() { Element = "Ammo", RisesOnly = true, Duration = ammoTime, Scale = ammoScale },
				new() { Element = "AmmoClip", RisesOnly = true, Duration = ammoTime, Scale = ammoScale },
				new()
				{
					Element = "SoldierHealth",
					MinChange = status.Get( "SoldierHealthAnimationStartMinChange", 10f ),
					Duration = status.Get( "SoldierHealthAnimationDuration", 0.5f ),
					Scale = status.Get( "SoldierHealthAnimationTargetScale", 1.25f ),
				},
			};
			hud.RevealBackdrop = "Layout";
			// Whole numbers in the data, unlike the rest.
			hud.RevealHeight = status["ReloadAreaHeight"] is IConvertible height ? Convert.ToSingle( height ) : 0;
			hud.RevealSpeed = status["ReloadAreaSpeed"] is IConvertible speed ? Convert.ToSingle( speed ) : 10;
		}
		hud.FireMode = Info.Automatic ? "AUTO" : Info.Burst ? "BURST" : "SINGLE";
		// The weapon's crosshair type picks among the pieces the crosshair widget names: lines and a dot by default, a circle
		// grown with the spread for shotguns, an oval for the duckbill, the grenade launcher's ranging marks.
		hud.CrosshairHidesWhileAiming = Info.CrosshairHidesOnZoom;
		if ( Host.Database.GetPartition( "ui/elements/widgets/crosshairwidget" )?.Root?.GetObject( "Object" ) is { } crosshair )
		{
			string Piece( string field ) => crosshair.Get<string>( field );
			switch ( Info.Crosshair?.ToLowerInvariant() )
			{
				case "default": hud.CrosshairLine = Piece( "DashId" ); hud.CrosshairDot = Piece( "DotId" ); break;
				case "dot": hud.CrosshairDot = Piece( "DotId" ); break;
				case "circle": hud.CrosshairRing = Piece( "ShotgunId" ); hud.CrosshairRingQuarter = true; hud.CrosshairRingScale = new Vector2( Info.CrosshairScaleMin, Info.CrosshairScaleMax ); break;
				case "oval": hud.CrosshairRing = Piece( "DuckbillId" ); hud.CrosshairRingScale = new Vector2( Info.CrosshairScaleMin, Info.CrosshairScaleMax ); break;
				case "grenade": hud.CrosshairRing = Piece( "GrenadeId" ); break;
			}
		}
	}

	void ConfigureAim( FrostbiteCombatWeapon weapon )
	{
		if ( Info.AimFov <= 0 || Info.HipFov <= 0 ) return;
		static float Tan( float degrees ) => MathF.Tan( degrees * MathF.PI / 360f );
		weapon.AimFovScale = Math.Clamp( Tan( Info.AimFov ) / Tan( Info.HipFov ), 0.02f, 1 );
		weapon.AimFovInTime = Info.AimFovInTime;
		weapon.AimFovOutTime = Info.AimFovOutTime;
		weapon.HipViewModelFov = Info.HipRenderFov;
		weapon.AimViewModelFov = Info.AimRenderFov;
		weapon.AimLookScale = Math.Clamp( Info.AimLookSpeed, 0.02f, 1 );
		// Battlefield 4's soldiers lean out from cover while aiming.
		weapon.LeansFromCover = true;
		// The soldier's cover peek: how far ahead it finds cover, and how far to the side it looks for a way round, in meters.
		if ( Host.Database.GetPartition( "gameplay/soldiers/mpsoldier" )?.Objects.FirstOrDefault( o => o.Type == "CoverPeekEntityData" ) is { } peek )
		{
			const float Inches = 39.37f;
			weapon.CoverReach = Math.Clamp( peek.Get( "DetectDistanceForward", 1.2f ), 0.3f, 4 ) * Inches;
			weapon.CoverSide = Math.Clamp( peek.Get( "DetectDistanceHorizontal", 0.4f ), 0.1f, 2 ) * Inches;
		}
		if ( Info.ScopeReticle is not null ) weapon.ScopeReticle = Host.LoadTexture( Info.ScopeReticle );
		if ( Info.HasGunSway && Info.Category != "shotgun" && Info.SpreadMin > 0 )
			weapon.AimSpreadScale = Math.Clamp( MathF.Max( Info.AimSpreadMin, 0.05f ) / Info.SpreadMin, 0.01f, 1 );
	}

	void ConfigureProjectile( FrostbiteCombatWeapon weapon )
	{
		if ( Info.Projectile is not { } p ) return;
		const float Inches = 39.37f;

		weapon.FiresProjectile = true;
		weapon.Projectile = new ProjectileConfig
		{
			Speed = p.Speed * Inches,
			MaxSpeed = p.Missile ? p.MaxSpeed * Inches : 0,
			Acceleration = p.Missile ? p.EngineStrength * Inches : 0,
			Gravity = MathF.Min( p.Gravity, 0 ) * Inches,
			Lifetime = p.TimeToLive,
			ArmTime = p.ArmTime,
			Damage = p.Damage,
			BlastDamage = p.BlastDamage,
			BlastRadius = p.BlastRadius * Inches,
			// The explosion prefab's push is a scale: BF4's rounds push with 2000.
			BlastForce = Math.Clamp( p.BlastImpulse / 2000f, 0.1f, 3 ),
			BlastMaterial = p.BlastMaterial,
			Fuse = p.Fuse,
			Bounce = p.Bounce,
			Pack = p.Pack,
			Sticks = p.Sticks,
			MaxCount = p.MaxCount,
			Remote = p.Remote,
			TriggerRadius = p.Infantry ? p.TriggerRadius * Inches : 0,
			TriggerAngle = p.TriggerAngle,
			TriggerDelay = p.TriggerDelay,
			// BF4 has no upright pace below its trigger speed, the sandbox walks at about half of it: halved, a walk sets it off, a crouch doesn't.
			TriggerSpeed = p.TriggerSpeed * Inches * 0.5f,
		};
		if ( p.Mesh is not null ) weapon.ProjectileModel = Model.Load( $"mount://{Host.Ident}/{p.Mesh}.vmdl" );
		if ( HandGrenadeClips.ThrownByHand( Host.Database, Info ) && FirstPersonRig.Get( Host.Database ) is { } fp && HandGrenadeClips.Get( fp ) is { } hand )
		{
			weapon.ReleaseDelay = hand.ReleaseTime;
			weapon.ThrowDuration = hand.Duration;
		}
	}

	Vector3 ViewOffset() => Info.Category switch
	{
		"pistol" => new Vector3( 16, -7, -6 ),
		"lmg" => new Vector3( 12, -8, -8 ),
		"sniper" => new Vector3( 10, -7, -7 ),
		_ => new Vector3( 13, -7, -7 ),
	};

	FrostbiteWeapons.Motion Motion()
	{
		var cycle = Info.BoltAction
			? Info.Category == "shotgun" ? FrostbiteWeaponModel.CycleAction.Pump : FrostbiteWeaponModel.CycleAction.Bolt
			: FrostbiteWeaponModel.CycleAction.None;

		float punch = Info.Category switch
		{
			"pistol" => Info.Damage >= 40 ? 1.6f : 0.8f,
			"smg" => 0.6f,
			"lmg" => 0.9f,
			"dmr" => 1.4f,
			"sniper" => 2.4f,
			"shotgun" => 2.2f,
			"launcher" => 2.4f,
			_ => 1,
		};

		return new FrostbiteWeapons.Motion( punch, ReloadTime, IncrementalReload, Info.DeployTime, cycle, CycleTime, IsSidearm );
	}

	// Shotguns that reload in under a second load one shell per reload.
	bool IncrementalReload => IsIncremental( Info );
	internal static bool IsIncremental( Bf4WeaponInfo w ) => w.ShellByShellReload || (w.Category == "shotgun" && w.ReloadTimeTactical < 1.2f);

	// The tactical reload: BF4's magazine sizes already count the chambered round.
	float ReloadTime => ReloadTimeOf( Info );
	internal static float ReloadTimeOf( Bf4WeaponInfo w ) => IsIncremental( w ) ? Math.Clamp( w.ReloadTimeTactical, 0.4f, 1.2f ) : w.ReloadTimeTactical;

	// Bolt and pump guns can't fire again until they've cycled.
	float CycleTime => CycleTimeOf( Info );
	internal static float CycleTimeOf( Bf4WeaponInfo w ) => w.Category == "shotgun" ? 0.6f : 1.0f;

	void Configure( BaseCombatWeapon weapon )
	{
		weapon.DisplayName = Info.Title;
		if ( Info.Icon is not null && Host.LoadTexture( Info.Icon ) is { } icon ) weapon.DisplayIcon = icon;
		weapon.HoldBone = "hold_r";
		weapon.HoldType = Info.Category switch
		{
			"pistol" => "pistol",
			"shotgun" => "shotgun",
			_ => "rifle",
		};
		weapon.HoldFallback = Info.Category == "pistol" ? "pistol" : "rifle";
		weapon.PreferredSlot = Info.Category switch
		{
			"pistol" => 1,
			"smg" or "shotgun" => 2,
			"assault" or "carbine" => 3,
			"lmg" or "dmr" or "sniper" => 4,
			_ => 5,
		};
		weapon.DeployTime = Info.DeployTime;

		// What a gun with fire modes starts from: its mode sets these.
		float rpm = Info.Burst && Info.RoundsPerMinuteBurst > 0 ? Info.RoundsPerMinuteBurst : Info.RoundsPerMinute;
		weapon.PrimaryDelay = 60f / Math.Clamp( rpm, 30, 1200 );
		if ( Info.BoltAction ) weapon.PrimaryDelay = MathF.Max( weapon.PrimaryDelay, CycleTime + 0.15f );
		weapon.PrimaryAutomatic = Info.Automatic;
		if ( weapon is FrostbiteCombatWeapon gun )
		{
			gun.RoundsPerMinute = Info.RoundsPerMinute;
			gun.BurstCount = Info.BurstCount;
			gun.BurstRoundsPerMinute = Info.RoundsPerMinuteBurst;
			gun.BurstGap = Info.BurstGap;
			gun.AutoOpensWithBurst = Info.AutoOpensWithBurst;
			// Bolt actions and launchers keep their one way of firing.
			if ( !Info.BoltAction && Info.Projectile is null ) gun.FireModes = new( Info.FireModes );
		}

		weapon.UsesAmmo = true;
		weapon.UsesClips = true;
		weapon.ClipMaxSize = Info.MagazineCapacity;
		weapon.AutoReload = true;
		weapon.IncrementalReloading = IncrementalReload;
		weapon.ReloadTime = ReloadTime;
		weapon.CanCancelReload = IncrementalReload;

		// BF4 soldiers have 100 health, like Sandbox players. Falloff isn't modelled, so close guns use their near damage and the rest the average.
		float damage = Info.Category is "shotgun" or "smg" or "pistol" ? Info.Damage : (Info.Damage + Info.DamageFar) * 0.5f;
		weapon.Ballistics = new BaseCombatWeapon.BallisticConfig
		{
			Damage = MathF.Max( 4, damage ),
			Pellets = Info.Pellets,
			Range = Math.Clamp( Info.MaxRange, 100, 2000 ) * 39.37f, // meters -> inches
			Radius = 1,
			Force = Info.Category switch { "sniper" => 600, "shotgun" => 80, _ => 200 },
			SpreadBase = Spread( Info.Category ),
			SpreadGrowth = SpreadGrowth(),
			SpreadRecovery = SpreadRecovery(),
		};
	}

	// Sandbox blooms once per shot, so a few shots' worth stands in for BF4's build-up of sustained fire.
	Vector2 SpreadGrowth()
	{
		if ( Info.HasGunSway && Info.Category != "shotgun" )
		{
			float growth = Math.Clamp( Info.SpreadPerShot * 4, 0, MathF.Max( 0, Info.SpreadMax - Info.SpreadMin ) );
			return new Vector2( growth, growth );
		}
		return Info.Category switch
		{
			"sniper" or "dmr" or "shotgun" => new Vector2( 0.5f, 0.5f ),
			"lmg" => new Vector2( 2.5f, 2.5f ),
			_ => new Vector2( 1.5f, 1.5f ),
		};
	}

	// Seconds for the bloom to settle at the gun's DecreasePerSecond.
	float SpreadRecovery()
	{
		if ( Info.HasGunSway && Info.Category != "shotgun" )
			return Math.Clamp( SpreadGrowth().x / Info.SpreadDecrease * 2, 0.1f, 1 );
		return Info.Category == "lmg" ? 0.5f : 0.3f;
	}

	// The base cone in degrees: the gun sway's hip cone, narrowed when aiming.
	Vector2 Spread( string category )
	{
		if ( category == "shotgun" )
		{
			float cone = Info.HasGunSway ? 3.5f : Info.SpreadMax > 1 ? Info.SpreadMax * 1.5f : 3.5f;
			return new Vector2( cone, cone );
		}
		if ( Info.HasGunSway )
		{
			float min = MathF.Max( Info.SpreadMin, 0.05f );
			return new Vector2( min, min );
		}
		return category switch
		{
			"sniper" => new Vector2( 0.05f, 0.05f ),
			"dmr" => new Vector2( 0.15f, 0.15f ),
			"pistol" => new Vector2( 0.4f, 0.4f ),
			"lmg" => new Vector2( 0.6f, 0.6f ),
			"smg" => new Vector2( 0.5f, 0.5f ),
			_ => new Vector2( 0.3f, 0.3f ),
		};
	}
}
