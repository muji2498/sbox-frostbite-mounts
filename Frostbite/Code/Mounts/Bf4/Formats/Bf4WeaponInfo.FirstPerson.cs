using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;

namespace FrostbiteMounts.Bf4;

public sealed partial class Bf4WeaponInfo
{
	// First person pieces, by naming convention next to the 3p mesh: {x}_mesh1p is the receiver, or {x}_1p_mesh beside {x}_3p_mesh.
	static void FindFirstPerson( AssetDatabase db, Bf4WeaponInfo info, string root, string folder )
	{
		var dir = info.Mesh3p[..(info.Mesh3p.LastIndexOf( '/' ) + 1)];
		var file = info.Mesh3p[(info.Mesh3p.LastIndexOf( '/' ) + 1)..];
		int at = file.IndexOf( "_mesh3p", StringComparison.OrdinalIgnoreCase );
		int suffixed = file.IndexOf( "_3p_mesh", StringComparison.OrdinalIgnoreCase );
		var prefix = at > 0 ? file[..at] : suffixed > 0 ? file[..suffixed] : info.Id;

		info.Mesh1p = FindMeshSet( db, $"{dir}{prefix}_mesh1p" ) ?? FindMeshSet( db, $"{dir}{info.Id}_mesh1p" ) ?? FindMeshSet( db, $"{dir}{prefix}_1p" );
		if ( info.Mesh1p is null ) return;

		ReadSockets( db, info );

		// The animation state is named after the weapon, else its folder or its mesh, and sits in a folder of that name
		// or in the mesh's (model98b/m98b, 870/remington870mcs). A variant sharing a mesh (aku12 on ak12's) has its own.
		var names = new[] { info.Id, folder, prefix };
		var folders = names.Select( name => $"{root}{name}/" ).Prepend( dir ).Distinct().ToList();
		info.AntState = names.SelectMany( name => folders.Select( f => $"animations/antanimations/{f}{name}_antstate_chunk" ) )
			.FirstOrDefault( db.Ebx.ContainsKey );
	}

	// Each socket is a bone plus the meshes that can go there. One with no unlock is always fitted.
	static void ReadSockets( AssetDatabase db, Bf4WeaponInfo info )
	{
		var part = db.GetPartition( info.Blueprint );
		if ( part is null ) return;

		var inverted = new HashSet<Guid>();
		foreach ( var o in part.Objects )
			if ( o.Type == "UnlockComponentData" && o.Get( "InvertUnlockTest", false ) && o["UnlockAssetGuid"] is Guid g ) inverted.Add( g );

		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var socket in part.Objects.Where( o => o.Type == "SocketData" ) )
		{
			var unlock = socket["UnlockAssetGuid"] is Guid u ? u : Guid.Empty;
			if ( unlock != Guid.Empty && !inverted.Contains( unlock ) ) continue;
			// A flashlight's or laser's beam, which these guns have no light to switch on.
			if ( socket.Get( "HideByLightToggle", false ) ) continue;

			var socketPose = Frostbite.Ant.BonePose.From( Frostbite.Resources.BoneTransform.From( socket.GetObject( "Transform" ) ) );
			foreach ( var entry in socket.GetArray( "AvailableObjects" ) )
			{
				var obj = Deref( entry );
				if ( obj?["Used1p"] is not EbxPointer { External: { } ext } ) continue;
				if ( db.ResolveFileGuid( ext.FileGuid, Roots ) is not { } asset || FindMeshSet( db, asset ) is not { } mesh ) continue;
				if ( !seen.Add( mesh ) ) break;

				var offset = socketPose.Then( Frostbite.Ant.BonePose.From( Frostbite.Resources.BoneTransform.From( obj.GetObject( "Transform" ) ) ) );
				var bone = socket["BoneName"] as string;
				var mesh3p = obj["Used3p"] is EbxPointer { External: { } ext3 } && db.ResolveFileGuid( ext3.FileGuid, Roots ) is { } asset3 ? FindMeshSet( db, asset3 ) : null;
				info.Parts1p.Add( new Part( mesh, mesh3p, string.IsNullOrEmpty( bone ) ? "Wep_Root" : bone, offset, obj.Type == "WeaponSkinnedSocketObjectData" ) );
				break;
			}
		}
	}
}
