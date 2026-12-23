using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;

namespace FrostbiteMounts.Bf4;

public sealed partial class Bf4WeaponInfo
{
	static void ReadAiming( AssetDatabase db, EbxObject data, List<EbxObject> modifiers, Bf4WeaponInfo info )
	{
		var controller = modifiers.Where( m => m.Type == "WeaponAimingSimulationModifier" ).Select( m => m["AimingController"] ).LastOrDefault( c => c is EbxPointer { External: not null } )
			?? data["AimingController"];
		if ( controller is not EbxPointer { External: { } ext } ) return;
		if ( db.ResolveFileGuid( ext.FileGuid, Roots ) is not { } name || db.GetPartition( name ) is not { } part ) return;
		var aiming = part.Objects.FirstOrDefault( o => o.Type == "SoldierAimingSimulationData" );
		if ( aiming is null ) return;

		EbxObject Level( object p ) => p is EbxPointer { External: { } e } && db.ResolveFileGuid( e.FileGuid, Roots ) is { } n
			? db.GetPartition( n )?.Objects.FirstOrDefault( o => o.Type == "ZoomLevelData" )
			: Deref( p );

		var levels = aiming.GetArray( "ZoomLevels" ).Select( Level ).ToList();
		if ( levels.Count < 2 || levels[0] is not { } hip || levels[1] is not { } aim ) return;
		float hipFov = hip.Get( "FieldOfView", 0f ), aimFov = aim.Get( "FieldOfView", 0f );
		if ( hipFov <= 0 || aimFov <= 0 ) return;

		info.AimingController = name[(name.LastIndexOf( '/' ) + 1)..];
		info.HipFov = hipFov;
		info.AimFov = aimFov;
		info.AimLookSpeed = aim.Get( "LookSpeedMultiplier", 1f );
		ReadRenderFov( data, modifiers, aiming.GetArray( "ZoomLevels" ), info );
		// Unset, the mesh is drawn through the level's own field of view.
		if ( info.HipRenderFov <= 0 ) info.HipRenderFov = hipFov;
		if ( info.AimRenderFov <= 0 ) info.AimRenderFov = aimFov;
		info.AimMoveSpeed = aim.Get( "MoveSpeedMultiplier", 1f );

		float transition = aiming.Get( "ZoomTransitionTime", 0.2f ), fov = aiming.Get( "FovTransitionTime", 0.15f );
		info.AimInTime = info.AimOutTime = transition;
		info.AimFovInTime = info.AimFovOutTime = fov;
		foreach ( var t in aiming.GetArray( "ZoomTransitionTimeArray" ).Select( Deref ).Where( t => t is not null ) )
		{
			int from = t.Get( "FromZoomLevel", -1 ), to = t.Get( "ToZoomLevel", -1 );
			if ( from == 0 && to == 1 ) { info.AimInTime = t.Get( "ZoomTransitionTime", transition ); info.AimFovInTime = t.Get( "FovTransitionTime", fov ); }
			if ( from == 1 && to == 0 ) { info.AimOutTime = t.Get( "ZoomTransitionTime", transition ); info.AimFovOutTime = t.Get( "FovTransitionTime", fov ); }
		}

		// A transition that's never played is marked 9999 s: keep the defaults.
		static float Sane( float seconds, float fallback ) => seconds is > 0 and <= 5 ? seconds : fallback;
		info.AimInTime = Sane( info.AimInTime, 0.2f );
		info.AimOutTime = Sane( info.AimOutTime, 0.2f );
		info.AimFovInTime = Sane( info.AimFovInTime, 0.15f );
		info.AimFovOutTime = Sane( info.AimFovOutTime, 0.15f );
	}

	// The first person mesh is drawn through its own field of view at each zoom level, which the modifiers set. The gun's
	// own set it when there; a bare gun's iron sights take what its other sets (a sight's, an underbarrel's) give the same
	// zoom level, the most common where they differ. 0 when none does.
	static void ReadRenderFov( EbxObject data, List<EbxObject> own, List<object> levels, Bf4WeaponInfo info )
	{
		static float Render( EbxObject m ) => Deref( m["WeaponZoomLevel"] )?.Get( "RenderFov", 0f ) ?? 0;
		static Guid? LevelOf( object p ) => p is EbxPointer { External: { } e } ? e.FileGuid : null;
		static bool IsZoom( EbxObject m ) => m?.Type == "WeaponZoomLevelModifier" && Render( m ) > 0;

		var all = data.GetArray( "WeaponModifierData" ).Select( Deref ).Where( e => e is not null )
			.SelectMany( e => e.GetArray( "Modifiers" ).Select( Deref ) ).Where( IsZoom ).ToList();

		float Pick( int index )
		{
			if ( own.Where( IsZoom ).LastOrDefault( m => m.Get( "ZoomLevelIndex", -1 ) == index ) is { } mine ) return Render( mine );
			var level = index < levels.Count ? LevelOf( levels[index] ) : null;
			var same = all.Where( m => m.Get( "ZoomLevelIndex", -1 ) == index && (index == 0 || level is not null && LevelOf( m["ZoomLevel"] ) == level) );
			return same.GroupBy( Render ).OrderByDescending( g => g.Count() ).Select( g => g.Key ).FirstOrDefault();
		}

		info.HipRenderFov = Pick( 0 );
		info.AimRenderFov = Pick( 1 );
	}

	// A transform's scale along its own axes, its rows' lengths; 1 where a row is empty.
	static Vector3 ScaleOf( Frostbite.Resources.BoneTransform t )
	{
		static float Length( Vector3 row ) => row.LengthSquared > 1e-12f ? row.Length : 1;
		return new( Length( t.Right ), Length( t.Up ), Length( t.Forward ) );
	}

	// Reads what's only seen aimed in: meshes drawn only while zoomed (Used1pZoom without Used1p), and reticle quads with their texture.
	static void ReadScope( AssetDatabase db, Bf4WeaponInfo info )
	{
		// Gadgets' bundles are with the guns'.
		var bundle = $"win32/weapons/{info.Id}_1p_bpb";
		if ( !db.Ebx.ContainsKey( bundle ) || db.GetPartition( bundle ) is not { } part ) return;

		var zoomOnly = new List<(Guid File, string Bone, Frostbite.Ant.BonePose Offset, Vector3 Scale)>();
		foreach ( var socket in part.Objects.Where( o => o.Type == "SocketData" ) )
		{
			if ( socket.Get( "HideByLightToggle", false ) ) continue;
			var socketTransform = Frostbite.Resources.BoneTransform.From( socket.GetObject( "Transform" ) );
			var socketPose = Frostbite.Ant.BonePose.From( socketTransform );
			var bone = socket["BoneName"] as string;
			foreach ( var obj in socket.GetArray( "AvailableObjects" ).Select( Deref ) )
			{
				if ( obj is null || obj["Used1p"] is EbxPointer { External: not null } || obj["Used1pZoom"] is not EbxPointer { External: { } zoom } ) continue;
				var transform = Frostbite.Resources.BoneTransform.From( obj.GetObject( "Transform" ) );
				var offset = socketPose.Then( Frostbite.Ant.BonePose.From( transform ) );
				zoomOnly.Add( (zoom.FileGuid, string.IsNullOrEmpty( bone ) ? "Wep_Root" : bone, offset, ScaleOf( socketTransform ) * ScaleOf( transform )) );
			}
		}
		if ( zoomOnly.Count == 0 ) return;

		var reticles = new Dictionary<Guid, string>();
		var variations = $"{bundle}/meshvariationdb_win32";
		if ( db.Ebx.ContainsKey( variations ) && db.GetPartition( variations )?.Root is { } mvdb )
		{
			foreach ( var entry in mvdb.GetArray( "Entries" ).Select( Deref ) )
			{
				if ( entry?["Mesh"] is not EbxPointer { External: { } mesh } ) continue;
				foreach ( var parameter in entry.GetArray( "Materials" ).Select( Deref ).SelectMany( m => m?.GetArray( "TextureParameters" ) ?? new() ).Select( Deref ) )
				{
					if ( parameter?["ParameterName"] is not string name || !name.Contains( "Reticule", StringComparison.OrdinalIgnoreCase ) ) continue;
					if ( parameter["Value"] is EbxPointer { External: { } tex } && db.ResolveFileGuid( tex.FileGuid, Roots ) is { } texture && db.Res.ContainsKey( texture ) )
						reticles.TryAdd( mesh.FileGuid, texture );
				}
			}
		}

		bool scopeView = zoomOnly.Any( z => !reticles.ContainsKey( z.File ) );
		foreach ( var z in zoomOnly )
		{
			if ( !reticles.TryGetValue( z.File, out var texture ) ) continue;
			if ( scopeView ) { info.ScopeReticle ??= texture; continue; }
			if ( db.ResolveFileGuid( z.File, Roots ) is { } asset && FindMeshSet( db, asset ) is { } mesh )
				info.Reticles1p.Add( new Reticle( new Part( mesh, null, z.Bone, z.Offset, false ), texture, z.Scale ) );
		}
	}
}
