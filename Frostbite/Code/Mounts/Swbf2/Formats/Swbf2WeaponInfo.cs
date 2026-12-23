using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;

namespace FrostbiteMounts.Swbf2;

/// <summary>
/// A STAR WARS Battlefront II soldier weapon.
/// </summary>
public sealed class Swbf2WeaponInfo
{
	public string Blueprint;
	public string Id;          // e.g. blasterrifle_e11
	public string Title;       // e.g. "E-11"
	public string Category; // rifles, pistols, heavy, longrange, shortrange, specials, heroes
	public string Mesh3p;      // MeshSet / MeshAsset name
	/// <summary>The first person mesh, the third person one's sibling; null where there's none.</summary>
	public string Mesh1p;
	/// <summary>The key of the weapon's WeaponAsset in the animation banks (its state's Weapon AntRef), or empty.</summary>
	public Guid AntWeapon;
	/// <summary>The field of view the first person model is drawn with, from the hip and aimed zoom levels; 0 where unset.</summary>
	public float HipRenderFov, AimRenderFov;
	/// <summary>Camera field of view and transition timing from AimingController; 0 where unset.</summary>
	public float HipFov, AimFov, AimLookSpeed = 1, AimInTime = 0.2f, AimOutTime = 0.2f, AimFovInTime = 0.2f, AimFovOutTime = 0.2f;
	public float DeployTime = 0.5f;
	/// <summary>The firing sound patch configuration or sound patch asset, or null.</summary>
	public string FireSound;
	public float RoundsPerMinute = 300;
	public float Damage = 25; // SWBF2 soldiers have ~150 hp
	public float DamageFar = 15;
	public float FalloffStart = 20, FalloffEnd = 40; // meters
	public int ShotsPerBurst = 1;
	public bool Automatic = true;
	public int ShotsToOverheat = 30;
	public float OverheatPenalty = 2;
	public float ProjectileSpeed = 350;
	public string BoltColor = "red";
	/// <summary>Seconds a bolt flies before it's gone, and its pull down in m/s² (Frostbite's sign: negative falls).</summary>
	public float ProjectileLifetime = 3, ProjectileGravity;
	/// <summary>The bolt's light from its trail effect: linear colour, length and radius of its tube, and reach, in metres. Null where it has none.</summary>
	public Vector3? BoltLight;
	public float BoltLength = 1.2f, BoltRadius = 0.025f, BoltReach = 3.5f;
	/// <summary>The hip fire HUD prefab the weapon imports, e.g. ui/ingame/hud/weapons/prefabs/pf_hud_weapon_blasterrifles.</summary>
	public string HudPrefab;

	static readonly string[] Categories = { "rifles", "pistols", "heavy", "longrange", "shortrange", "specials", "heroes" };

	// Finds weapon blueprints by naming convention, without reading any files.
	public static IEnumerable<string> FindBlueprints( AssetDatabase db )
	{
		foreach ( var name in db.Ebx.Keys )
		{
			if ( !name.StartsWith( "gameplay/equipment/", StringComparison.Ordinal ) ) continue;
			var parts = name.Split( '/' );
			if ( parts.Length != 5 || !Categories.Contains( parts[2] ) ) continue;
			var file = parts[4];
			if ( !file.StartsWith( "w_", StringComparison.Ordinal ) ) continue;
			if ( file.EndsWith( "_class" ) || file.EndsWith( "_schematics" ) || file.EndsWith( "_sp" ) || file.EndsWith( "_survival" )
				|| file.EndsWith( "_ai" ) || file.EndsWith( "_npc" ) || file.Contains( "altfire" ) || file.Contains( "_1p" ) || file.Contains( "offhand" ) )
				continue;
			yield return name;
		}
	}

	public static Swbf2WeaponInfo Read( AssetDatabase db, string blueprint )
	{
		var part = db.GetPartition( blueprint );
		var data = part?.Objects.FirstOrDefault( o => o.Type == "SoldierWeaponData" );
		if ( data is null ) return null;

		var parts = blueprint.Split( '/' );
		const string HudPrefabs = "ui/ingame/hud/weapons/prefabs/pf_hud_weapon_";
		var info = new Swbf2WeaponInfo
		{
			Blueprint = blueprint,
			// A weapon may import its scope's HUD beside, or instead of, its hip fire one.
			HudPrefab = part.Imports.Select( i => db.ResolveFileGuid( i.FileGuid, "ui/ingame/hud/" ) )
				.Where( n => n is not null && n.StartsWith( HudPrefabs, StringComparison.OrdinalIgnoreCase ) && !n.Contains( "_scope_" ) )
				.Distinct().OrderBy( n => n.Contains( "lightsaber" ) ).FirstOrDefault(),
			Category = parts[2],
			Id = parts[4][2..],
		};
		info.Title = Humanize( info.Id );

		foreach ( var state in data.GetArray( "WeaponStates" ).OfType<EbxObject>() )
		{
			if ( state["Mesh3p"] is EbxPointer { External: { } ext } )
			{
				var name = db.ResolveFileGuid( ext.FileGuid, "gameplay/equipment/" );
				if ( name is not null && db.Res.TryGetValue( name, out var res ) && res.ResType == Frostbite.Resources.MeshSet.ResType )
				{
					info.Mesh3p = name;
					if ( state["Weapon"] is EbxObject { } antRef && antRef["AssetGuid"] is Guid key ) info.AntWeapon = key;
					break;
				}
			}
		}
		if ( info.Mesh3p is null ) return null;
		info.Mesh1p = FirstPersonMesh( db, info.Mesh3p );

		// A zoom level is the weapon's own or a shared one in another file.
		var zoom = data.GetArray( "ZoomLevels" ).Select( z => Follow( db, z ) ).Where( z => z is not null ).Select( z => z.Get( "RenderFov", 0f ) ).ToList();
		if ( zoom.Count > 0 ) info.HipRenderFov = zoom[0];
		if ( zoom.Count > 1 ) info.AimRenderFov = zoom[1];
		ReadAiming( db, data, info );

		if ( data["WeaponFiring"] is EbxPointer { External: { } firingRef } &&
			db.ResolveFileGuid( firingRef.FileGuid, "gameplay/equipment/" ) is { } firingName &&
			db.GetPartition( firingName ) is { } firingPart &&
			firingPart.Root is { } firing )
		{
			info.DeployTime = Math.Clamp( Find<float>( firing, "DeployTime", info.DeployTime ), 0.15f, 2f );
			info.RoundsPerMinute = Find<float>( firing, "RateOfFire", info.RoundsPerMinute );
			info.ShotsPerBurst = Math.Max( 1, Find<int>( firing, "NumberOfBulletsPerBurst", 1 ) );
			int fireLogic = Find<int>( firing, "FireLogicType", 2 );
			info.Automatic = fireLogic == 2;

			float heatPerBullet = Find<float>( firing, "HeatPerBullet", 0 );
			float threshold = Find<float>( firing, "OverHeatThreshold", 1 );
			if ( heatPerBullet > 0 ) info.ShotsToOverheat = Math.Clamp( (int)MathF.Ceiling( threshold / heatPerBullet ), 1, 500 );
			info.OverheatPenalty = Math.Clamp( Find<float>( firing, "OverHeatPenaltyTime", 2 ), 0.5f, 6 );

			if ( firingPart.Objects.FirstOrDefault( o => o.Type == "FiringFunctionData" ) is { } primaryFire &&
				primaryFire["Sound"] is EbxPointer { External: { } sndRef } )
				info.FireSound = db.ResolveFileGuid( sndRef.FileGuid, db.Conventions.SoundRoots );

			if ( FindRaw( firing, "ProjectileData" ) is EbxPointer { External: { } projRef } &&
				db.ResolveFileGuid( projRef.FileGuid, "gameplay/equipment/" ) is { } projName &&
				db.GetPartition( projName ) is { } projPart )
			{
				var bullet = projPart.Objects.FirstOrDefault( o => o.Type.Contains( "BulletEntityData" ) || o.Type.Contains( "ProjectileEntityData" ) );
				if ( bullet is not null )
				{
					info.Damage = bullet.Get( "StartDamage", info.Damage );
					info.DamageFar = bullet.Get( "EndDamage", info.DamageFar );
					info.FalloffStart = bullet.Get( "DamageFalloffStartDistance", info.FalloffStart );
					info.FalloffEnd = bullet.Get( "DamageFalloffEndDistance", info.FalloffEnd );
					info.ProjectileSpeed = bullet.Get( "InitialSpeed", info.ProjectileSpeed );
					info.ProjectileLifetime = bullet.Get( "TimeToLive", info.ProjectileLifetime );
					info.ProjectileGravity = bullet.Get( "Gravity", 0f );
					var trail = FindRaw( bullet, "TrailEffect3P" ) as EbxPointer ?? FindRaw( bullet, "TrailEffect1P" ) as EbxPointer ?? FindRaw( bullet, "TrailEffect" ) as EbxPointer;
					if ( trail is { External: { } trailRef } && db.ResolveFileGuid( trailRef.FileGuid, "fx/" ) is { } trailName )
						ReadBoltLight( db, trailName, info );
				}
			}
		}

		// Bolt colour from the muzzle flash effect name.
		foreach ( var mod in part.Objects.Where( o => o.Type == "WeaponFiringEffectsModifier" ) )
		{
			if ( FindRaw( mod, "Effect" ) is EbxPointer { External: { } fx } &&
				db.ResolveFileGuid( fx.FileGuid, "fx/weapons/" ) is { } fxName )
			{
				foreach ( var c in new[] { "red", "blue", "green", "yellow", "orange", "purple", "white" } )
					if ( fxName.Contains( c, StringComparison.OrdinalIgnoreCase ) ) { info.BoltColor = c; break; }
				break;
			}
		}

		// Some weapons attach their firing sound patch directly on the blueprint rather than on FiringFunctionData.
		info.FireSound ??= part.Imports
			.Select( i => db.ResolveFileGuid( i.FileGuid, db.Conventions.SoundRoots ) )
			.Where( n => n is not null && n.Contains( "sound/weapons/blasters/", StringComparison.OrdinalIgnoreCase ) && n.EndsWith( "_spc", StringComparison.OrdinalIgnoreCase ) )
			.OrderBy( n => n.Contains( "charge", StringComparison.OrdinalIgnoreCase ) || n.Contains( "powershot", StringComparison.OrdinalIgnoreCase ) || n.Contains( "altfire", StringComparison.OrdinalIgnoreCase ) || n.Contains( "shotgun", StringComparison.OrdinalIgnoreCase ) )
			.FirstOrDefault();

		return info;
	}

	static void ReadAiming( AssetDatabase db, EbxObject data, Swbf2WeaponInfo info )
	{
		if ( data["AimingController"] is not EbxPointer { External: { } ext } ) return;
		if ( db.ResolveFileGuid( ext.FileGuid, "gameplay/equipment/" ) is not { } name || db.GetPartition( name ) is not { } part ) return;
		var aiming = part.Objects.FirstOrDefault( o => o.Type == "SoldierAimingSimulationData" );
		if ( aiming is null ) return;

		EbxObject Level( object p ) => p is EbxPointer { External: { } e } && db.ResolveFileGuid( e.FileGuid, "gameplay/" ) is { } n
			? db.GetPartition( n )?.Objects.FirstOrDefault( o => o.Type == "ZoomLevelData" )
			: EbxObject.From( p );

		var levels = aiming.GetArray( "ZoomLevels" ).Select( Level ).ToList();
		if ( levels.Count < 2 || levels[0] is not { } hip || levels[1] is not { } aim ) return;
		float hipFov = hip.Get( "FieldOfView", 0f ), aimFov = aim.Get( "FieldOfView", 0f );
		if ( hipFov <= 0 || aimFov <= 0 ) return;

		info.HipFov = hipFov;
		info.AimFov = aimFov;
		info.AimLookSpeed = aim.Get( "LookSpeedMultiplier", 1f );
		static float Sane( float seconds, float fallback ) => seconds is > 0 and <= 5 ? seconds : fallback;
		info.AimInTime = info.AimOutTime = Sane( aiming.Get( "ZoomTransitionTime", 0.2f ), 0.2f );
		info.AimFovInTime = info.AimFovOutTime = Sane( aiming.Get( "FovTransitionTime", 0.2f ), 0.2f );
	}

	// The bolt's tube light, or else any light, in its trail effect.
	static void ReadBoltLight( AssetDatabase db, string effect, Swbf2WeaponInfo info )
	{
		if ( db.GetPartition( effect ) is not { } part ) return;
		var lights = part.Objects.Where( o => o.Type is "PbrTubeLightEntityData" or "PbrSphereLightEntityData" or "PbrPointLightEntityData" ).ToList();
		var light = lights.FirstOrDefault( o => o.Type == "PbrTubeLightEntityData" ) ?? lights.FirstOrDefault();
		if ( light?.GetObject( "Color" ) is not { } c ) return;
		var color = new Vector3( c.Get( "x", 1f ), c.Get( "y", 1f ), c.Get( "z", 1f ) );
		if ( color.x + color.y + color.z <= 0 ) return;
		info.BoltLight = color;
		if ( light.Type == "PbrTubeLightEntityData" )
		{
			info.BoltLength = Math.Clamp( light.Get( "TubeWidth", info.BoltLength ), 0.6f, 1.8f );
			info.BoltRadius = Math.Clamp( light.Get( "TubeRadius", info.BoltRadius ), 0.015f, 0.04f );
		}
		info.BoltReach = Math.Clamp( light.Get( "AttenuationRadius", info.BoltReach ), 1, 8 );
	}

	static object FindRaw( EbxObject root, string field )
	{
		var visited = new HashSet<EbxObject>();
		var stack = new Stack<EbxObject>();
		stack.Push( root );
		while ( stack.Count > 0 )
		{
			var o = stack.Pop();
			if ( !visited.Add( o ) ) continue;
			if ( o.Fields.TryGetValue( field, out var v ) && v is not null && !(v is EbxPointer p && p.IsNull) ) return v;

			foreach ( var value in o.Fields.Values.Reverse() )
			{
				switch ( value )
				{
					case EbxObject s: stack.Push( s ); break;
					case EbxPointer { Internal: { } i }: stack.Push( i ); break;
					case List<object> list:
						for ( int k = list.Count - 1; k >= 0; k-- )
						{
							if ( list[k] is EbxObject ls ) stack.Push( ls );
							else if ( list[k] is EbxPointer { Internal: { } li } ) stack.Push( li );
						}
						break;
				}
			}
		}
		return null;
	}

	static T Find<T>( EbxObject root, string field, T fallback )
	{
		var v = FindRaw( root, field );
		if ( v is T t ) return t;
		try { return v is null ? fallback : (T)Convert.ChangeType( v, typeof( T ) ); }
		catch { return fallback; }
	}

	static readonly string[] NoiseWords = { "blasterrifle", "pistol", "heavyblaster", "longrange", "shortrange", "special", "rifle" };

	// "blasterrifle_e11" -> "E-11".
	static EbxObject Follow( AssetDatabase db, object value ) => value switch
	{
		EbxObject o => o,
		EbxPointer { Internal: { } o } => o,
		EbxPointer { External: { } ext } => db.ResolveFileGuid( ext.FileGuid, "gameplay/" ) is { } name && db.GetPartition( name ) is { } part
			? part.Objects.FirstOrDefault( x => x.InstanceGuid == ext.ClassGuid ) : null,
		_ => null,
	};

	// The blueprint names only the third person mesh; the first person one sits beside it, as …_1p_mesh to …_3p_mesh or …_mesh1p_mesh to …_mesh3p_mesh.
	static string FirstPersonMesh( AssetDatabase db, string mesh3p )
	{
		foreach ( var (third, first) in new[] { ("_mesh3p_mesh", "_mesh1p_mesh"), ("_3p_mesh", "_1p_mesh") } )
		{
			if ( !mesh3p.EndsWith( third, StringComparison.Ordinal ) ) continue;
			if ( db.Res.TryGetValue( mesh3p[..^third.Length] + first, out var res ) && res.ResType == Frostbite.Resources.MeshSet.ResType ) return res.Name;
		}
		return null;
	}

	public static string Humanize( string id )
	{
		var words = id.Split( '_', StringSplitOptions.RemoveEmptyEntries ).Where( w => !NoiseWords.Contains( w ) ).ToList();
		if ( words.Count == 0 ) words = id.Split( '_' ).ToList();

		return string.Join( " ", words.Select( w =>
		{
			int letters = 0;
			while ( letters < w.Length && char.IsLetter( w[letters] ) ) letters++;
			if ( letters > 0 && letters <= 4 && letters < w.Length && char.IsDigit( w[letters] ) )
				return w[..letters].ToUpperInvariant() + "-" + w[letters..].ToUpperInvariant();
			return char.ToUpperInvariant( w[0] ) + w[1..];
		} ) );
	}
}
