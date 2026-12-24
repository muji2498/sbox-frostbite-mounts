using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;

namespace FrostbiteMounts.Bf4;

public sealed partial class Bf4WeaponInfo
{
	static void ReadFiring( AssetDatabase db, EbxObject fire, Bf4WeaponInfo info )
	{
		if ( Deref( fire["FireLogic"] ) is { } logic )
		{
			info.RoundsPerMinute = logic.Get( "RateOfFire", info.RoundsPerMinute );
			info.RoundsPerMinuteBurst = logic.Get( "RateOfFireForBurst", 0f );

			var modes = logic.GetArray( "FireLogicTypeArray" ).Select( ToInt ).ToList();
			int mode = logic.Get( "FireLogicType", FireAuto );
			if ( !modes.Contains( mode ) ) modes.Add( mode );
			info.Automatic = modes.Contains( FireAuto );
			info.Burst = !info.Automatic && modes.Contains( FireBurst );
			info.BoltAction = modes.Contains( FireBolt ) || mode == FireBolt;
			// The type it starts in, then the others the fire mode button cycles through.
			info.FireModes = modes.Prepend( mode ).Select( FireModeOf ).Distinct().ToList();
			// Unset (-1) on every gun but the AN-94, whose automatic fire opens with its two round burst and the pause after it.
			float gap = logic.Get( "DelayBetweenBursts", -1f );
			info.BurstGap = Math.Max( 0, gap );
			info.AutoOpensWithBurst = gap >= 0 && info.FireModes.Contains( WeaponFireMode.Automatic );

			float full = logic.Get( "ReloadTime", info.ReloadTime );
			float tactical = logic.Get( "ReloadTimeBulletsLeft", full );
			info.ReloadTime = Math.Clamp( full, 0.3f, 8 );
			info.ReloadTimeTactical = Math.Clamp( tactical > 0 ? tactical : full, 0.3f, 8 );

			// ReloadLogic 1: one round at a time.
			info.ShellByShellReload = logic.Get( "ReloadLogic", 0 ) == 1;
		}

		if ( Deref( fire["Ammo"] ) is { } ammo )
		{
			info.MagazineCapacity = Math.Clamp( ammo.Get( "MagazineCapacity", info.MagazineCapacity ), 1, 300 );
			info.Magazines = Math.Clamp( ammo.Get( "NumberOfMagazines", info.Magazines ), 1, 20 );
		}

		if ( Deref( fire["Shot"] ) is { } shot )
		{
			// The shot's counts are unsigned.
			info.BurstCount = Math.Max( 1, ToInt( shot["NumberOfBulletsPerBurst"] ?? 1 ) );
			info.Pellets = Math.Clamp( ToInt( shot["NumberOfBulletsPerShell"] ?? 1 ), 1, 24 );
			if ( Deref( shot["InitialSpeed"] ) is { } speed ) info.MuzzleVelocity = speed.Get( "z", info.MuzzleVelocity );

			if ( shot["ProjectileData"] is EbxPointer { External: { } projRef } &&
				db.ResolveFileGuid( projRef.FileGuid, Roots.Append( "weapons/" ).ToArray() ) is { } projName &&
				db.GetPartition( projName ) is { } projPart )
			{
				// The pointer names the projectile's entity data by instance; older paths: the first bullet, else the root.
				var bullet = projPart.Objects.FirstOrDefault( o => o.InstanceGuid == projRef.ClassGuid )
					?? projPart.Objects.FirstOrDefault( o => o.Type.Contains( "BulletEntityData" ) ) ?? projPart.Root;
				if ( bullet is not null )
				{
					info.Shoots = true;
					info.Damage = bullet.Get( "StartDamage", bullet.Get( "Damage", info.Damage ) );
					info.DamageFar = bullet.Get( "EndDamage", bullet.Get( "Damage", info.DamageFar ) );
					info.FalloffStart = bullet.Get( "DamageFalloffStartDistance", info.FalloffStart );
					info.FalloffEnd = bullet.Get( "DamageFalloffEndDistance", info.FalloffEnd );
					info.Material = MaterialOf( bullet, info.Material );
					info.Projectile = ReadProjectile( db, bullet, info.MuzzleVelocity );
				}
			}
		}

		if ( Deref( fire["WeaponDispersion"] ) is { } dispersion && Deref( dispersion["StandDispersion"] ) is { } stand )
		{
			float min = stand.Get( "MinAngle", 0f ), max = stand.Get( "MaxAngle", 0f );
			if ( max > 0 )
			{
				info.SpreadMin = min;
				info.SpreadMax = max;
				info.SpreadPerShot = stand.Get( "IncreasePerShot", info.SpreadPerShot );
			}
		}
	}

	// What a round or a blast hits with, by its place in a level's material grid.
	static int MaterialOf( EbxObject dealt, int otherwise ) =>
		Deref( dealt?["MaterialPair"] )?["Packed"] is IConvertible packed ? Frostbite.Levels.MaterialGrid.IndexOf( Convert.ToUInt32( packed ) ) : otherwise;

	static WeaponFireMode FireModeOf( int type ) => type switch
	{
		FireAuto => WeaponFireMode.Automatic,
		FireBurst => WeaponFireMode.Burst,
		_ => WeaponFireMode.Single,
	};

	// A launcher's round: a grenade (BulletEntityData with an Explosion) or a rocket (MissileEntityData). Null for a plain bullet.
	const float MinGrenadeBlast = 20;

	static ProjectileInfo ReadProjectile( AssetDatabase db, EbxObject entity, float launchSpeed )
	{
		if ( entity.Type is not ("BulletEntityData" or "MissileEntityData" or "GrenadeEntityData" or "ExplosionPackEntityData") ) return null;
		var blast = Deref( entity["Explosion"] );
		float blastDamage = blast?.Get( "BlastDamage", 0f ) ?? 0;
		bool missile = entity.Type.Contains( "Missile" );
		// An anti-air missile has no blast, only its hit.
		if ( blastDamage <= 0 && !missile ) return null;

		var p = new ProjectileInfo
		{
			Type = entity.Type,
			Missile = missile,
			Speed = launchSpeed > 0 ? launchSpeed : entity.Get( "InitialSpeed", 50f ),
			MaxSpeed = missile ? entity.Get( "MaxSpeed", 0f ) : 0,
			EngineStrength = missile ? entity.Get( "EngineStrength", 0f ) : 0,
			Gravity = entity.Get( "Gravity", missile ? 0f : -9.81f ),
			TimeToLive = entity.Get( "TimeToLive", 0f ),
			ArmTime = entity.Get( "TimeToArmExplosion", entity.Get( "TimeToArm", 0f ) ),
			Damage = entity.Get( "Damage", entity.Get( "StartDamage", 0f ) ),
			Guided = missile && entity["LockingController"] is EbxPointer { IsNull: false },
			BlastDamage = blastDamage,
			BlastRadius = blast?.Get( "BlastRadius", 0f ) ?? 0,
			InnerBlastRadius = blast?.Get( "InnerBlastRadius", 0f ) ?? 0,
			BlastImpulse = blast?.Get( "BlastImpulse", 0f ) ?? 0,
			BlastMaterial = MaterialOf( blast, -1 ),
		};
		if ( entity.Type == "GrenadeEntityData" )
		{
			p.Fuse = entity.Get( "DetonateOnTimeout", false ) ? p.TimeToLive : 0;
			p.TimeToLive = 0;
			p.Bounce = Math.Clamp( entity.Get( "CollisionSpeedMultiplier", 0.3f ), 0, 1 );
		}
		else if ( entity.Type == "ExplosionPackEntityData" ) ReadPack( entity, p );
		if ( p.Speed <= 0 || (p.Damage <= 0 && p.BlastDamage <= 0) ) return null; // a designator's dummy (SP visor)
		// Grenades whose work is their effect (a flash, fire, smoke), and packs only a vehicle sets off.
		if ( p.Fuse > 0 && p.BlastDamage < MinGrenadeBlast ) return null;
		if ( p.Pack && !p.Remote && !p.Infantry ) return null;
		if ( entity["Mesh"] is EbxPointer { External: { } mesh } && db.ResolveFileGuid( mesh.FileGuid, Roots ) is { } meshAsset )
			p.Mesh = FindMeshSet( db, meshAsset );
		return p;
	}

	// What sets a pack off: its thrower's detonator, or a soldier walking into the cone in front of it.
	static void ReadPack( EbxObject entity, ProjectileInfo p )
	{
		p.Pack = true;
		p.Gravity = -9.81f * entity.Get( "GravityScale", 1f );
		p.Sticks = entity.Get( "IsAttachable", false );
		p.MaxCount = entity["MaxCount"] is IConvertible max ? Convert.ToInt32( max ) : 0;
		foreach ( var trigger in entity.GetArray( "ExplosionPackTriggers" ).Select( Deref ).Where( t => t is not null ) )
		{
			if ( trigger.Type == "ExplosionPackRemoteDetonatorTrigger" ) p.Remote = true;
			else if ( trigger.Type == "ExplosionPackInfantryTrigger" ) p.Infantry = true;
		}
		if ( Deref( entity["SoldierDetonationData"] ) is { } soldier && p.Infantry )
		{
			// Unset, BF4's own reach for it.
			p.TriggerRadius = soldier.Get( "Radius", 0f ) is > 0 and var radius ? radius : 3;
			p.TriggerAngle = soldier.Get( "UseAngle", false ) ? soldier.Get( "Angle", 0f ) : 0;
			p.TriggerDelay = soldier.Get( "SoldierDetonationActivationDelay", 0f );
			p.TriggerSpeed = soldier.Get( "MinSpeedForActivation", 0f );
		}
	}

	// BF4 keeps a gun's real spread and recoil in its gun sway asset (WeaponFiringData.WeaponSway).
	static void ReadGunSway( AssetDatabase db, EbxObject weaponFiring, Bf4WeaponInfo info )
	{
		if ( weaponFiring?["WeaponSway"] is not EbxPointer { External: { } ext } ) return;
		if ( db.ResolveFileGuid( ext.FileGuid, Roots ) is not { } name || db.GetPartition( name ) is not { } part ) return;
		var sway = part.Objects.FirstOrDefault( o => o.Type == "GunSwayData" );
		var stand = Deref( sway?["Stand"] );
		if ( stand is null ) return;

		var hip = Deref( stand["NoZoom"] );
		if ( Deref( hip?["BaseValue"] ) is { } cone && cone.Get( "MaxAngle", 0f ) > 0 )
		{
			info.HasGunSway = true;
			info.SpreadMin = cone.Get( "MinAngle", info.SpreadMin );
			info.SpreadMax = cone.Get( "MaxAngle", info.SpreadMax );
			info.SpreadPerShot = cone.Get( "IncreasePerShot", info.SpreadPerShot );
			info.SpreadDecrease = MathF.Max( 0.1f, cone.Get( "DecreasePerSecond", info.SpreadDecrease ) );
		}
		if ( Deref( Deref( stand["Zoom"] )?["BaseValue"] ) is { } aim && aim.Get( "MaxAngle", 0f ) > 0 )
		{
			info.AimSpreadMin = aim.Get( "MinAngle", info.AimSpreadMin );
			info.AimSpreadMax = aim.Get( "MaxAngle", info.AimSpreadMax );
		}

		if ( Deref( hip?["Recoil"] ) is { } recoil )
		{
			info.RecoilUp = recoil.Get( "RecoilAmplitudeIncPerShot", 0f );
			info.RecoilSideMin = recoil.Get( "HorizontalRecoilAmplitudeIncPerShotMin", 0f );
			info.RecoilSideMax = recoil.Get( "HorizontalRecoilAmplitudeIncPerShotMax", 0f );
			info.RecoilMax = recoil.Get( "RecoilAmplitudeMax", info.RecoilMax );
			info.RecoilDecrease = recoil.Get( "RecoilAmplitudeDecreaseFactor", info.RecoilDecrease );
		}
		info.FirstShotRecoil = sway.Get( "FirstShotRecoilMultiplier", 1f );

		if ( Deref( Deref( stand["Zoom"] )?["Recoil"] ) is { } aimRecoil )
		{
			info.AimRecoilUp = aimRecoil.Get( "RecoilAmplitudeIncPerShot", 0f );
			info.AimRecoilSideMin = aimRecoil.Get( "HorizontalRecoilAmplitudeIncPerShotMin", 0f );
			info.AimRecoilSideMax = aimRecoil.Get( "HorizontalRecoilAmplitudeIncPerShotMax", 0f );
			info.AimRecoilMax = aimRecoil.Get( "RecoilAmplitudeMax", info.RecoilMax );
			info.AimRecoilDecrease = aimRecoil.Get( "RecoilAmplitudeDecreaseFactor", info.RecoilDecrease );
		}
		else
		{
			info.AimRecoilUp = info.RecoilUp;
			info.AimRecoilSideMin = info.RecoilSideMin;
			info.AimRecoilSideMax = info.RecoilSideMax;
			info.AimRecoilMax = info.RecoilMax;
			info.AimRecoilDecrease = info.RecoilDecrease;
		}
	}
}
