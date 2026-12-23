using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Resources;

namespace FrostbiteMounts.Swbf2;

/// <summary>
/// Builds the prefabs for one STAR WARS Battlefront II weapon.
/// </summary>
sealed class WeaponPrefab( Swbf2WeaponInfo info, WeaponPrefab.Kind kind ) : ResourceLoader<Mount>
{
	public enum Kind { Pickup, WorldModel, ViewModel }

	public Swbf2WeaponInfo Info { get; } = info;

	PrefabFile _prefab;

	public static string PickupPath( Swbf2WeaponInfo w ) => $"entities/weapons/swbf2_{w.Id}.prefab";
	public static string WorldModelPath( Swbf2WeaponInfo w ) => $"weapons/swbf2/{w.Id}_wm.prefab";
	public static string ViewModelPath( Swbf2WeaponInfo w ) => $"weapons/swbf2/{w.Id}_vm.prefab";

	string ModelPath => $"mount://{Host.Ident}/{Info.Mesh3p}.vmdl";

	protected override object Load()
	{
		var model = Model.Load( ModelPath );
		var muzzle = FrostbiteWeapons.MuzzlePosition( Host.Database, Info.Mesh3p, model );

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
				case Kind.WorldModel: BuildWorldModel( model, muzzle ); break;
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
		weapon.WorldModelPrefab = worldPrefab;
		weapon.ViewModelPrefab = viewPrefab;

		if ( Audio is { } audio )
		{
			var sfx = root.AddComponent<FrostbiteWeaponSounds>();
			if ( audio.Fire is not null ) sfx.Fire = SoundUrl( "fire" );
			if ( audio.DryFire is not null ) sfx.DryFire = SoundUrl( "dryfire" );
		}

		root.AddComponent<ModelCollider>().Model = model;
		root.AddComponent<Rigidbody>();

		var standalone = new GameObject( root, true, "standalone_wm" );
		AddWeaponModel( standalone, model, muzzle, Vector3.Zero, overlay: false );
		root.AddComponent<FrostbiteDroppedModel>().Dropped = standalone;
		ConfigureMovement( root.AddComponent<FrostbiteMovement>() );
		ConfigureCamera( root.AddComponent<FrostbiteShoulderCamera>() );
		ConfigureHud( root.AddComponent<FrostbiteHud>() );

		FrostbiteWeapons.AddThumbnailCamera( root, model, muzzle );
	}

	// Soldier speeds, jump height and combat roll from DefaultSoldierPhysics and Ability_Evade_CharacterState.
	void ConfigureMovement( FrostbiteMovement movement )
	{
		var info = Swbf2MovementInfo.Of( Host.Database );
		float scale = FrostbiteModelLoader.Scale;
		movement.WalkSpeed = info.WalkSpeed * scale;
		movement.RunSpeed = info.SprintSpeed * scale;
		movement.DuckedSpeed = info.CrouchSpeed * scale;
		// v = sqrt(2 * g * h), with s&box default gravity 800 in/s^2.
		movement.JumpSpeed = MathF.Sqrt( 2f * 800f * info.JumpHeight * scale );
		movement.BackwardScale = info.BackwardScale;
		movement.StrafeScale = info.StrafeScale;
		movement.MaxEvadeCharges = info.EvadeCharges;
		movement.EvadeDuration = MathF.Max( info.EvadeDuration, 0.75f );
		movement.EvadeRechargeTime = info.EvadeRechargeTime;
		movement.EvadeSpeed = info.SprintSpeed * 1.45f * scale;
		movement.EvadeMount = Host.Ident;
		movement.EvadeSkeleton = "characters/rigs/humanoids/walrus_humanmale";
		movement.EvadeBank = "animations/antanimations/gameplay/bundles/sharedbundles/common/animation/sharedbundleanimation_common_win32_antstate";
		movement.EvadeFrontClip = "A_HM_Rifle_Dodge_Front_01";
		movement.EvadeBackClip = "A_HM_Rifle_Dodge_Back_01";
		movement.EvadeLeftClip = "A_HM_Rifle_Dodge_Left_01";
		movement.EvadeRightClip = "A_HM_Rifle_Dodge_Right_01";
	}

	void ConfigureCamera( FrostbiteShoulderCamera camera )
	{
		var info = Swbf2CameraInfo.Read( FirstPersonRig.Get( Host.Database )?.Animations );
		float scale = FrostbiteModelLoader.Scale;
		camera.Height = info.Height * scale;
		camera.CrouchedHeight = info.CrouchedHeight * scale;
		camera.Side = info.Side * scale;
		camera.Distance = info.Distance * scale;
	}

	// The soldier HUD's player bar, its health and evade charges filled in, and the crosshair the weapon's HUD prefab draws.
	void ConfigureHud( FrostbiteHud hud )
	{
		hud.Mount = Host.Ident;
		hud.Widget = "ui/ingame/hud/soldier/screens/defaultsoldierhudwidget";
		hud.DesignHeight = 1080;
		hud.Show = new() { "Player Bar" };
		// Parts of the bar for progression, battle points, vehicles and traits, and the extra health a boost gives.
		hud.Hidden = new()
		{
			"ExperienceBarWidget", "SupplyHUDWidget", "VehicleHealth", "ShieldBar", "TraitsWidget_SPonly", "BonusHealth", "PlayerHealthPositionBoost",
			"PassiveAbilityMessaging_DamageReduction", "PassiveabilityMessaging_DamageIncrease",
		};
		hud.Texts = new() { "HealthNumber=health", "Charges CounterText=evade" };
		hud.CentredTexts = new() { "Charges CounterText" };
		hud.Meters = new() { "BaseHealth=health", "Progress CircleActive=evade", "Progress CircleInactive=evadespent" };
		hud.Spent = new() { "Progress CircleActive", "Progress Separators", "Charges CounterText" };
		hud.SpentColorOf = "Progress CircleInactive";
		// A mark on the evade circle between each charge.
		hud.Repeats = new() { "Progress SeparatorsBG=evadecharges", "Progress Separators=evadecharges" };
		// The game's own sums: the player bar is a pixel and a half to each point of the most health there is, at least 300,
		// the health bar 140 less with a dash to each hundred, and the line under it 3 below its edge.
		hud.Widths = new();
		foreach ( var name in new[] { "Player Bar", "PlayerRoundWidget", "PlayerHealth" } )
			hud.Widths.Add( $"{name}=maxhealth*1.5>300" );
		foreach ( var name in new[] { "HealthBar", "HealthBarRaw", "SegmentedHealthBar", "BG bottom line", "BaseHealth", "BaseHealthRegen" } )
			hud.Widths.Add( $"{name}=maxhealth*1.5-140>160" );
		hud.Heights = new() { "PlayerHealth=40" };
		hud.Dashes = new() { "BaseHealth=maxhealth*0.01", "BaseHealthRegen=maxhealth*0.01" };
		hud.LineWidths = new() { "BaseHealth=14", "BaseHealthRegen=14" };
		// The evade circle flashes as the player rolls: its line swells from 0.8 to 2, with the marks 3 wider than it, and the
		// dark behind the line and the marks 4 and 7 wider. The game's soft edges add three quarters of a pixel to each.
		foreach ( var (name, wider) in new[] { ("Progress CircleActive", 0f), ("Progress CircleInactive", 0f), ("Progress Separators", 3f), ("Progress CircleBG", 4f), ("Progress SeparatorsBG", 7f) } )
			hud.Swells.Add( FormattableString.Invariant( $"{name}={0.8f + 0.75f + wider},{2 + 0.75f + wider}" ) );
		hud.EvadeMeterTime = 0.35f;
		hud.Offsets = new() { "BG bottom line=0,10" };
		ConfigureCrosshair( hud );
	}

	// A crosshair widget named for the HUD prefab, as the game's own pairs them (pf_hud_weapon_blasterrifles draws
	// CrosshairBlasterRifles), or for the weapon's class: its dot, and the first shape it repeats round the centre as the lines.
	void ConfigureCrosshair( FrostbiteHud hud )
	{
		const string Prefabs = "ui/ingame/hud/weapons/prefabs/pf_hud_weapon_", Widgets = "ui/ingame/hud/weapons/widgets/crosshairs/crosshair";
		var ui = Frostbite.Ui.UiLibrary.Of( Host.Database );
		var name = Info.HudPrefab?.StartsWith( Prefabs, StringComparison.OrdinalIgnoreCase ) == true ? Info.HudPrefab[Prefabs.Length..].ToLowerInvariant() : "";
		var candidates = new List<string>();
		for ( var n = name; n.Length > 0; n = n.Contains( '_' ) ? n[..n.LastIndexOf( '_' )] : "" )
			candidates.Add( n.Replace( "_", "" ) );
		// Weapons that import no hip fire HUD draw their class's.
		candidates.Add( Info.Category switch
		{
			"rifles" => "blasterrifles",
			"pistols" => "pistol",
			"heavy" => "heavyblasters",
			"shortrange" => "shortrange",
			"longrange" => "longrange",
			_ => "default",
		} );
		candidates.Add( "default" );
		var widget = candidates.Select( c => ui.Widget( Widgets + c ) ).FirstOrDefault( w => w is not null );
		if ( widget is null ) return;

		var elements = widget.Layers.Where( l => l.Visible ).SelectMany( l => l.Elements ).Where( e => e.Visible && e.Shape?.Shape is not null ).ToList();
		if ( elements.FirstOrDefault( e => string.Equals( e.InstanceName, "dot", StringComparison.OrdinalIgnoreCase ) ) is { } dot )
			hud.CrosshairDot = dot.Shape.Shape;
		if ( elements.FirstOrDefault( e => e.Shape.Repeats ) is { Shape: var lines } )
		{
			hud.CrosshairLine = lines.Shape;
			hud.CrosshairLineAngles = Enumerable.Range( 0, lines.Copies + 1 ).Select( i => (lines.StartAngle + lines.StepAngle * i) % 360 ).ToList();
			// The repeat's spacing sets how far the lines' centres stand from the middle at rest.
			if ( ui.VectorShape( lines.Shape ) is { } shape )
				hud.CrosshairGap = MathF.Max( lines.Spacing - shape.LayoutRect.w * 0.5f, 0 );
		}
		hud.CrosshairHidesWhileAiming = Info.Category == "longrange";
	}

	void BuildWorldModel( Model model, Vector3 muzzle )
	{
		var root = new GameObject( true, $"{Info.Id}_wm" );
		AddWeaponModel( root, model, muzzle, Vector3.Zero, overlay: false );
	}

	void BuildViewModel( Model model, Vector3 muzzle )
	{
		// The game's hands and gun, animated by its clips, when the first person rig builds.
		var arms = Info.Mesh1p is null || Info.AntWeapon == Guid.Empty ? null : Model.Load( $"mount://{Host.Ident}/{ViewModelLoader.ModelName( Info )}.vmdl" );
		if ( arms is { IsError: false, BoneCount: > 0 } && ViewModelLoader.Muzzle( Host.Database, Info.Mesh1p ) is { } tip )
		{
			var animated = new GameObject( true, $"{Info.Id}_vm" );
			AddWeaponModel( animated, arms, tip, Vector3.Zero, overlay: true, clips: true );
			return;
		}

		var root = new GameObject( true, $"{Info.Id}_vm" );

		// No first person arms: hold the gun low and to the right of the camera.
		var offset = Info.Category == "pistols" ? new Vector3( 16, -7, -6 ) : new Vector3( 14, -7, -7 );
		AddWeaponModel( root, model, muzzle, offset, overlay: true );
	}

	void AddWeaponModel( GameObject go, Model model, Vector3 muzzle, Vector3 offset, bool overlay, bool clips = false )
	{
		// Blasters don't eject casings; overheat reloads are a vent, animated like a magazine change.
		var motion = new FrostbiteWeapons.Motion(
			Punch: Info.Category switch { "pistols" => 0.8f, "longrange" => 1.8f, "shortrange" => 1.8f, "heavy" => 0.9f, _ => 0.8f },
			ReloadDuration: Info.OverheatPenalty,
			IncrementalReload: false,
			DeployDuration: Info.DeployTime,
			Cycle: FrostbiteWeaponModel.CycleAction.None,
			CycleDuration: 0,
			Sidearm: Info.Category == "pistols" );
		var weaponModel = FrostbiteWeapons.AddWeaponModel( go, model, muzzle, null, offset, viewModel: overlay, motion, brass: false );
		if ( overlay )
		{
			weaponModel.AimInDuration = Info.AimInTime;
			weaponModel.AimOutDuration = Info.AimOutTime;
			SetSounds( weaponModel );
		}
		if ( !clips ) return;
		weaponModel.Renderer.UseAnimGraph = false;
		weaponModel.UseClips = true;
		weaponModel.FollowBone = "Wep_Root";
		weaponModel.MuzzleOffset = muzzle;
		// Sway and kick turn around the hands rather than the eye.
		weaponModel.RotationCenter = new Vector3( 12, -3, -5 );
	}

	WeaponAudio Audio => WeaponAudio.Get( Host.Database, Info );
	string SoundUrl( string key ) => $"mount://{Host.Ident}/{WeaponAudio.SoundPath( Info, key )}";

	void SetSounds( FrostbiteWeaponModel weaponModel )
	{
		if ( Audio is not { } audio ) return;
		if ( audio.Deploy is not null ) weaponModel.DeploySoundPath = SoundUrl( "deploy" );
		if ( audio.Reload is not null ) weaponModel.ClipSounds.Add( $"Reload={SoundUrl( "reload" )}" );
		if ( audio.ZoomIn is not null ) weaponModel.ClipSounds.Add( $"ZoomIn={SoundUrl( "zoomin" )}" );
		if ( audio.ZoomOut is not null ) weaponModel.ClipSounds.Add( $"ZoomOut={SoundUrl( "zoomout" )}" );
	}

	void ConfigureAim( FrostbiteCombatWeapon weapon )
	{
		if ( Info.HipFov <= 0 || Info.AimFov <= 0 || Info.AimFov >= Info.HipFov ) return;
		float TanHalf( float deg ) => MathF.Tan( deg * MathF.PI / 360f );
		weapon.AimFovScale = TanHalf( Info.AimFov ) / TanHalf( Info.HipFov );
		weapon.AimFovInTime = Info.AimFovInTime;
		weapon.AimFovOutTime = Info.AimFovOutTime;
		weapon.AimLookScale = Math.Clamp( Info.AimLookSpeed, 0.1f, 1f );
	}
	void Configure( FrostbiteCombatWeapon weapon )
	{
		weapon.DisplayName = Info.Title;
		weapon.HoldBone = "hold_r";
		weapon.HoldType = Info.Category == "pistols" ? "pistol" : "rifle";
		weapon.PreferredSlot = Info.Category switch
		{
			"pistols" => 1,
			"rifles" or "shortrange" => 2,
			"heavy" or "longrange" => 3,
			_ => 4,
		};

		weapon.PrimaryDelay = 60f / Math.Clamp( Info.RoundsPerMinute, 30, 1200 );
		weapon.PrimaryAutomatic = Info.Automatic;

		// Blasters overheat instead of using magazines: a bottomless clip.
		weapon.UsesAmmo = true;
		weapon.UsesClips = true;
		weapon.ClipMaxSize = Info.Category switch
		{
			"pistols" => 15,
			"longrange" => 8,
			"shortrange" => 6,
			"heavy" => 60,
			_ => 30,
		};
		weapon.ReloadTime = Info.OverheatPenalty;
		// The game's own first person model is drawn through the weapon's render field of view; the bare third person gun isn't.
		if ( Info.Mesh1p is not null && Info.AntWeapon != Guid.Empty )
		{
			weapon.HipViewModelFov = Info.HipRenderFov;
			weapon.AimViewModelFov = Info.AimRenderFov;
		}
		weapon.AutoReload = true;

		// SWBF2 soldiers have ~150 health, Sandbox players 100.
		float damage = Info.Damage > 0 ? Info.Damage : 25;
		weapon.Ballistics = new BaseCombatWeapon.BallisticConfig
		{
			Damage = MathF.Max( 5, damage * (100f / 150f) ),
			Pellets = Info.Category == "shortrange" ? 6 : 1,
			Range = 8192,
			Radius = 1,
			Force = 200,
			SpreadBase = Info.Category == "shortrange" ? new Vector2( 4, 4 ) : Info.Category == "longrange" ? new Vector2( 0.05f, 0.05f ) : new Vector2( 0.3f, 0.3f ),
			SpreadGrowth = new Vector2( 1, 1 ),
			SpreadRecovery = 0.25f,
		};

		// Blasters fire bolts that fly, not bullets that hit at once.
		float scale = FrostbiteModelLoader.Scale;
		weapon.FiresProjectile = true;
		weapon.ProjectilesPerShot = weapon.Ballistics.Pellets;
		weapon.Projectile = new ProjectileConfig
		{
			Speed = Math.Clamp( Info.ProjectileSpeed, 20, 2000 ) * scale,
			Gravity = Info.ProjectileGravity * scale,
			Lifetime = Math.Clamp( Info.ProjectileLifetime, 0.5f, 10 ),
			Damage = weapon.Ballistics.Damage,
		};
		var light = Info.BoltLight ?? BoltColors.GetValueOrDefault( Info.BoltColor, new Vector3( 1, 0.28f, 0.2f ) );
		// The light's colour at its brightest channel's full strength.
		float peak = MathF.Max( light.x, MathF.Max( light.y, light.z ) );
		weapon.Bolt = new BoltLook
		{
			Color = new Color( light.x / peak, light.y / peak, light.z / peak ),
			Length = Info.BoltLength * scale,
			Width = Math.Clamp( Info.BoltRadius * 2 * scale, 1.0f, 3.0f ),
			LightRadius = Info.BoltReach * scale,
		};
	}

	// Bolt colours by the colour word in a muzzle effect's name, where the trail effect has no light.
	static readonly Dictionary<string, Vector3> BoltColors = new()
	{
		["red"] = new( 1, 0.28f, 0.2f ),
		["blue"] = new( 0.2f, 0.45f, 1 ),
		["green"] = new( 0.3f, 1, 0.3f ),
		["yellow"] = new( 1, 0.85f, 0.2f ),
		["orange"] = new( 1, 0.5f, 0.1f ),
		["purple"] = new( 0.7f, 0.3f, 1 ),
		["white"] = new( 1, 1, 1 ),
	};
}
