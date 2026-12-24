using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;

namespace FrostbiteMounts.Bf4;

/// <summary>
/// A Battlefield 4 soldier weapon.
/// </summary>
public sealed partial class Bf4WeaponInfo
{
	public string Blueprint;
	public string Id;              // ak12
	public string Title;           // AK-12
	public string Category; // assault, carbine, lmg, smg, dmr, sniper, shotgun, pistol, launcher
	public string Mesh3p;          // MeshSet res name
	public string Mesh1p; // first person receiver, skinned to the weapon skeleton
	public string Icon;
	public List<Part> Parts1p = new(); // default barrel, magazine and sights of the 1p gun

	public sealed record Part( string Mesh, string Mesh3p, string Bone, Frostbite.Ant.BonePose Offset, bool Skinned );
	public string AntState;

	// The HUD's crosshair: its type id (default, circle, oval, dot, ...), how far it grows with spread, and whether aiming hides it.
	public string Crosshair = "default";
	public float CrosshairScaleMin = 1, CrosshairScaleMax = 1;
	public bool CrosshairHidesOnZoom = true;

	public sealed class ProjectileInfo
	{
		public string Type;
		public bool Missile;
		public string Mesh;
		public float Speed; // launch speed
		public float MaxSpeed; // top speed under its engine (0: none)
		public float EngineStrength;   // a rocket's push, m/s^2
		public float Gravity;          // m/s^2, negative is down
		public float TimeToLive;       // 0: until it hits
		public float ArmTime; // a dud before this long in flight
		public float Damage;           // direct hit
		public bool Guided; // has a locking controller (fired unguided here)
		public float BlastDamage, BlastRadius, InnerBlastRadius, BlastImpulse;
		public int BlastMaterial = -1; // in a level's material grid
		public float Fuse;   // a thrown grenade goes off this long after the throw (0: when it hits)
		public float Bounce; // the share of its speed a grenade keeps off a bounce
		// An explosive pack (C4, a claymore): it lands, or sticks where it hits, and waits to be set off.
		public bool Pack;
		public bool Sticks;
		public int MaxCount;   // how many one soldier can have out (0: any)
		public bool Remote;    // set off by its thrower
		public bool Infantry;  // set off by a soldier passing in front of it
		public float TriggerRadius, TriggerAngle, TriggerDelay, TriggerSpeed;
	}
	public ProjectileInfo Projectile;    // null for guns that fire bullets
	public float RoundsPerMinute = 600;
	public float RoundsPerMinuteBurst;
	public bool Automatic = true;
	public bool Burst;
	public bool BoltAction;
	public List<WeaponFireMode> FireModes = new(); // the first is the one it starts in
	public int BurstCount = 1;
	public float BurstGap; // seconds after a burst before the next (0: none past the burst rate's)
	public bool AutoOpensWithBurst; // its automatic fire starts each pull with a burst at the burst rate (the AN-94's)
	public int Pellets = 1;
	public int MagazineCapacity = 30;
	public int Magazines = 4;
	public float ReloadTime = 2.5f;      // full reload, empty magazine
	public float ReloadTimeTactical = 2; // reload with rounds left
	public bool ShellByShellReload; // one round at a time
	public float DeployTime = 0.6f;
	public bool Shoots;       // its shot names a projectile: a knife's doesn't
	public float Damage = 25; // BF4 soldiers have 100 hp, like Sandbox players
	public float DamageFar = 18;
	public int Material = -1; // its round's material, the row it hits things with in a level's material grid
	public float FalloffStart = 8, FalloffEnd = 50; // meters
	public float MuzzleVelocity = 600;   // m/s
	public float MaxRange = 200;         // meters
	public float SpreadMin = 0.2f, SpreadMax = 1.5f, SpreadPerShot = 0.1f; // degrees
	public float SpreadDecrease = 15;    // degrees per second
	public bool HasGunSway;
	public float AimSpreadMin = 0.2f, AimSpreadMax = 1.5f; // aimed down sights

	// Recoil (GunSwayRecoilData, standing hip fire), degrees.
	public float RecoilUp;               // muzzle climb per shot
	public float RecoilSideMin, RecoilSideMax;
	public float RecoilMax = 10;
	public float RecoilDecrease = 30;
	public float FirstShotRecoil = 1;

	// Aimed down sights; -1 uses the hip values.
	public float AimRecoilUp = -1, AimRecoilSideMin, AimRecoilSideMax, AimRecoilMax = -1, AimRecoilDecrease = -1;

	// Aiming down sights (SoldierAimingSimulationData), 0 when the gun has none.
	public float HipFov, AimFov; // ZoomLevels[0] and [1] FieldOfView, degrees
	public float HipRenderFov, AimRenderFov; // the 1p mesh's own, the same levels' WeaponZoomLevel RenderFov; 0 when unset
	public float AimInTime = 0.12f, AimOutTime = 0.15f; // ZoomTransitionTime, in and out
	public float AimFovInTime = 0.15f, AimFovOutTime = 0.25f; // FovTransitionTime, the same
	public float AimLookSpeed = 1, AimMoveSpeed = 1; // ZoomLevels[1] Look/MoveSpeedMultiplier
	public string AimingController;
	// A scope only looked through: its reticle, drawn over the zoomed view in place of the gun.
	public string ScopeReticle;
	// A sight's reticle seen only while aiming: a quad fitted in the sight, and its texture.
	public List<Reticle> Reticles1p = new();
	// Scale: the sight's quad is modelled larger than it's drawn and scaled down where it's attached.
	public sealed record Reticle( Part Part, string Texture, Vector3 Scale );
	public int WeaponClass;

	public Guid? FireSound; // SoundPatchConfigurationAsset of the firing function
	public List<Guid> Sounds = new(); // the blueprint's other sound configurations

	// FireLogicType: 0 single, 1 bolt action, 2 automatic, 3 burst, 4 hold and release.
	const int FireSingle = 0, FireBolt = 1, FireAuto = 2, FireBurst = 3;

	// Guns live under weapons, launchers under gadgets, and the same under each expansion's folder.
	static readonly string[] Roots = new[] { "" }.Concat( Enumerable.Range( 0, 8 ).Select( n => $"xp{n}/" ) )
		.SelectMany( xp => new[] { $"{xp}gameplay/weapons/", $"{xp}gameplay/gadgets/" } ).ToArray();

	static (string Expansion, string Path) SplitExpansion( string name )
	{
		int slash = name.IndexOf( '/' );
		bool xp = slash > 2 && name.StartsWith( "xp", StringComparison.OrdinalIgnoreCase ) && name[2..slash].All( char.IsDigit );
		return xp ? (name[..(slash + 1)], name[(slash + 1)..]) : ("", name);
	}

	static readonly string[] SkipFolders =
	{
		"common", "gadgets", "grenades", "knife", "knives", "defib", "repairtool", "c4", "claymore", "m67", "m34", "v40",
		"flare", "medkit", "ammobag", "mortar", "ugs", "soflam", "mav", "eod", "motionsensor", "tugs", "eodbot", "radiobeacon",
		"incendiary", "rgo", "m18", "minigun", "bipod", "xm25", "ballisticshield", "fieldupgrades", "unlocks", "customization",
	};

	// Singleplayer, AI and stand-in copies of a weapon that's already listed.
	static readonly string[] CopySuffixes = { "_sp", "_ai", "_nightvision", "_dummy" };

	// Finds the files that may be weapon blueprints by naming convention, without reading any; Read turns down the rest.
	public static IEnumerable<string> FindBlueprints( AssetDatabase db )
	{
		// The index has no order of its own: sorted, the guns list the same way every load.
		foreach ( var name in db.Ebx.Keys.Order( StringComparer.OrdinalIgnoreCase ) )
		{
			var path = SplitExpansion( name ).Path;
			bool gadget = path.StartsWith( "gameplay/gadgets/", StringComparison.OrdinalIgnoreCase );
			if ( !gadget && !path.StartsWith( "gameplay/weapons/", StringComparison.OrdinalIgnoreCase ) ) continue;
			var parts = path.Split( '/' );
			if ( parts.Length != 4 ) continue;
			var folder = parts[2].ToLowerInvariant();
			var file = parts[3].ToLowerInvariant();
			if ( !gadget && SkipFolders.Contains( folder ) ) continue;
			if ( file.StartsWith( "u_" ) || file.Contains( "mesh" ) || CopySuffixes.Any( file.EndsWith ) ) continue;

			// A blueprint is named after its folder, give or take dashes, or a model in it (galil/galilace, 870/remington870mcs),
			// or is what one of the folder's unlocks (u_{blueprint}) unlocks (model98b/m98b).
			var bare = folder.Replace( "-", "" );
			bool unlocked = db.Ebx.ContainsKey( name[..(name.LastIndexOf( '/' ) + 1)] + "u_" + parts[3] );
			if ( !file.Replace( "-", "" ).Contains( bare ) && !unlocked ) continue;
			yield return name;
		}
	}

	public static Bf4WeaponInfo Read( AssetDatabase db, string blueprint )
	{
		var part = db.GetPartition( blueprint );
		var data = part?.Objects.FirstOrDefault( o => o.Type == "SoldierWeaponData" );
		if ( data is null ) return null;

		var (xp, path) = SplitExpansion( blueprint );
		var parts = path.Split( '/' );
		var info = new Bf4WeaponInfo
		{
			Blueprint = blueprint,
			Id = parts[3].ToLowerInvariant(),
			WeaponClass = data.Get( "WeaponClass", 0 ),
		};
		info.Title = Humanize( info.Id );
		info.MaxRange = data.Get( "MaxRangeMeterDistance", info.MaxRange );

		// The MeshAsset points at a MeshSet res of the same name, or with a "_mesh" suffix.
		foreach ( var state in data.GetArray( "WeaponStates" ).OfType<EbxObject>() )
		{
			if ( state["Mesh3p"] is EbxPointer { External: { } ext } &&
				db.ResolveFileGuid( ext.FileGuid, Roots ) is { } meshAsset &&
				FindMeshSet( db, meshAsset ) is { } meshSet )
			{
				info.Mesh3p = meshSet;
				break;
			}
		}
		info.Mesh3p ??= FindMeshSet( db, $"{xp}{parts[0]}/{parts[1]}/{parts[2]}/{info.Id}_mesh3p" );
		if ( info.Mesh3p is null || info.Mesh3p.Contains( "dummy", StringComparison.OrdinalIgnoreCase ) ) return null;
		FindFirstPerson( db, info, $"{xp}{parts[0]}/{parts[1]}/", parts[2] );

		var weaponFiring = Follow( db, data["WeaponFiring"] );
		info.DeployTime = Math.Clamp( weaponFiring?.Get( "DeployTime", info.DeployTime ) ?? info.DeployTime, 0.2f, 2 );

		var fire = Follow( db, weaponFiring?["PrimaryFire"] );
		if ( fire is not null ) ReadFiring( db, fire, info );
		ReadGunSway( db, weaponFiring, info );
		var modifiers = OwnModifiers( db, data, $"{xp}{parts[0]}/{parts[1]}/{parts[2]}/u_{parts[3]}" );
		ReadAiming( db, data, modifiers, info );
		ReadScope( db, info );
		ReadHud( db, data, info );

		// Kept as file guids: naming them means indexing every sound file.
		if ( fire?["Sound"] is EbxPointer { External: { } fireSound } ) info.FireSound = fireSound.FileGuid;
		foreach ( var o in part.Objects.Where( o => o.Type == "SoundEntityData" ) )
			if ( o["Sound"] is EbxPointer { External: { } s } && !info.Sounds.Contains( s.FileGuid ) )
				info.Sounds.Add( s.FileGuid );

		// A gadget is only a weapon here if it launches a round; nothing is one without a shot, as knives are.
		if ( parts[1].Equals( "gadgets", StringComparison.OrdinalIgnoreCase ) && info.Projectile is null ) return null;
		if ( !info.Shoots ) return null;

		info.Category = Categorize( info );
		info.Icon = FindIcon( db, info.Id );

		return info;
	}

	// The modifiers the gun comes with: its WeaponModifierData keyed to its own unlock asset ({folder}/u_{x}).
	static List<EbxObject> OwnModifiers( AssetDatabase db, EbxObject data, string unlockName )
	{
		var result = new List<EbxObject>();
		var unlock = db.Ebx.ContainsKey( unlockName ) ? db.GetPartition( unlockName )?.Root : null;
		if ( unlock is null || unlock.InstanceGuid == Guid.Empty ) return result;
		foreach ( var entry in data.GetArray( "WeaponModifierData" ).Select( Deref ) )
			if ( entry?["UnlockAssetGuid"] is Guid g && g == unlock.InstanceGuid )
				result.AddRange( entry.GetArray( "Modifiers" ).Select( Deref ).Where( m => m is not null ) );
		return result;
	}

	static string FindMeshSet( AssetDatabase db, string name )
	{
		if ( db.Res.TryGetValue( name, out var res ) && res.ResType == Frostbite.Resources.MeshSet.ResType ) return res.Name;
		if ( db.Res.TryGetValue( name + "_mesh", out res ) && res.ResType == Frostbite.Resources.MeshSet.ResType ) return res.Name;
		return null;
	}

	static void ReadHud( AssetDatabase db, EbxObject data, Bf4WeaponInfo info )
	{
		if ( Deref( data["Hud"] ) is not { } hud ) return;
		info.CrosshairScaleMin = hud.Get( "CrosshairScaleMin", 1f );
		info.CrosshairScaleMax = Math.Max( info.CrosshairScaleMin, hud.Get( "CrosshairScaleMax", 1f ) );
		if ( Follow( db, hud["CrosshairType"] ) is { } type )
		{
			info.Crosshair = type.Get( "CrosshairTypeId", info.Crosshair );
			info.CrosshairHidesOnZoom = type.Get( "HideOnZoom", true );
		}
		else if ( hud.Get( "CrosshairTypeId", "" ) is { Length: > 0 } id ) info.Crosshair = id;
	}

	// Follows a pointer, into another partition if it's external: a gadget's firing lives in its own asset.
	static EbxObject Follow( AssetDatabase db, object value )
	{
		if ( Deref( value ) is { } o ) return o;
		if ( value is not EbxPointer { External: { } ext } || db.ResolveFileGuid( ext.FileGuid, Roots ) is not { } name ) return null;
		var part = db.GetPartition( name );
		return part?.Objects.FirstOrDefault( x => x.InstanceGuid == ext.ClassGuid ) ?? part?.Root;
	}

	static EbxObject Deref( object value ) => value switch
	{
		EbxObject o => o,
		EbxPointer { Internal: { } i } => i,
		_ => null,
	};

	static int ToInt( object v )
	{
		try { return Convert.ToInt32( v ); }
		catch { return -1; }
	}
}
