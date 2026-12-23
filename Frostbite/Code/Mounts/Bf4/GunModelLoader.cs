using System;
using System.Text.RegularExpressions;
using Frostbite;
using Frostbite.Ant;
using Frostbite.Resources;

namespace FrostbiteMounts.Bf4;

/// <summary>
/// A Battlefield 4 gun's third person model.
/// </summary>
sealed class GunModelLoader( Bf4WeaponInfo info ) : ResourceLoader<Mount>
{
	public static string ModelName( Bf4WeaponInfo w ) => $"weapons/bf4/{w.Id}_gun";

	// Third person clip to the view model's name for the same moment, so one component drives both.
	static readonly (string Clip, string As)[] ThirdPersonClips =
	{
		("IK_NoAddon_StandPose", "IdlePose"),
		("Reload_NoAddon_Stand", "ReloadClipFull"),
		("Reload_Stand", "ReloadClipFull"),
		("Reload_NoAddon_Crouch", "ReloadClipFull"),
	};

	protected override object Load()
	{
		var db = Host.Database;
		if ( db is null ) return Model.Error;

		try
		{
			return Build( db );
		}
		catch ( Exception e )
		{
			Log.Warning( $"BF4: failed to build gun model for {info.Id}: {e.Message}" );
			return Model.Error;
		}
	}

	Model Build( AssetDatabase db )
	{
		using var materialScope = FrostbiteMaterials.BuildScope();
		var builder = Model.Builder.WithName( Path );
		var hull = new List<Vector3>();

		var skeleton = db.GetPartition( FirstPersonRig.WeaponSkeletonName )?.Root is { } root ? Skeleton.FromEbx( FirstPersonRig.WeaponSkeletonName, root ) : null;
		if ( skeleton is null )
		{
			GunMesh.Add( Host, db, builder, Path, info.Mesh3p, null, 0, null, hull: hull );
			foreach ( var part in info.Parts1p )
				GunMesh.Add( Host, db, builder, Path, part.Mesh3p ?? part.Mesh, null, 0, part.Skinned ? null : part.Offset, hull: hull );
			if ( hull.Count >= 4 ) builder.AddCollisionHull( hull );
			return materialScope.Anchor( builder.Create() );
		}

		var rig = new AntRig( skeleton );
		int wepRoot = rig.Index.TryGetValue( "Wep_Root", out var r ) ? r : 0;
		var fp = info.AntState is null ? null : FirstPersonRig.Get( db );
		var clips = ThirdPersonClipsFor( db, fp );
		var rest = RestPose( db, rig, wepRoot, fp, clips.GetValueOrDefault( "IdlePose" ) );

		for ( int i = 0; i < skeleton.BoneCount; i++ )
		{
			int parent = skeleton.Parents[i];
			var t = rest[i].ToTransform();
			builder.AddBone( skeleton.BoneNames[i], FrostbiteModelLoader.ConvertPosition( t.Translation ), FrostbiteModelLoader.ConvertRotation( t ),
				parent >= 0 ? skeleton.BoneNames[parent] : null );
		}

		// Vertices moved from the bind pose into the rest pose, still weighted to their bones.
		Func<int, BonePose?> bake = b => b < skeleton.BoneCount ? rest[b].Then( rig.BindModel[b].Inverse() ) : null;
		int Identity( int b ) => b < skeleton.BoneCount ? b : -1;

		GunMesh.Add( Host, db, builder, Path, info.Mesh3p, Identity, wepRoot, null, _ => wepRoot, hull, bake );
		foreach ( var part in info.Parts1p )
		{
			int bone = rig.Index.TryGetValue( part.Bone, out var pb ) ? pb : wepRoot;
			GunMesh.Add( Host, db, builder, Path, part.Mesh3p ?? part.Mesh, Identity, bone, part.Skinned ? null : rest[bone].Then( part.Offset ), _ => wepRoot, hull, bake );
		}

		// The rest pose as a loop, and the gun's other clips, re-rooted on Wep_Root.
		var restLocal = ToLocal( rig, rest );
		foreach ( var (name, clip) in clips )
		{
			bool still = clip.FrameCount <= 1 || name == "IdlePose";
			var anim = builder.AddAnimation( name, clip.Fps ).WithLooping( still );
			int frames = still ? 2 : Math.Max( clip.FrameCount, 2 );
			for ( int f = 0; f < frames; f++ )
			{
				if ( name == "IdlePose" ) { anim.AddFrame( LocalTransforms( rig, rest ) ); continue; }
				var local = restLocal.ToArray();
				rig.ApplyLocal( clip, f, local );
				anim.AddFrame( LocalTransforms( rig, ReRoot( rig.ToModel( local ), wepRoot ) ) );
			}
		}
		if ( !clips.ContainsKey( "IdlePose" ) )
		{
			var anim = builder.AddAnimation( "IdlePose", 30 ).WithLooping( true );
			anim.AddFrame( LocalTransforms( rig, rest ) );
			anim.AddFrame( LocalTransforms( rig, rest ) );
		}

		if ( hull.Count >= 4 ) builder.AddCollisionHull( hull );
		return materialScope.Anchor( builder.Create() );
	}

	Dictionary<string, AntClip> ThirdPersonClipsFor( AssetDatabase db, FirstPersonRig fp )
	{
		var result = new Dictionary<string, AntClip>( StringComparer.OrdinalIgnoreCase );
		if ( fp is null || info.AntState is null ) return result;

		var bankName = info.AntState.Replace( "_antstate_chunk", "_3p_antstate_chunk" );
		if ( !db.Ebx.ContainsKey( bankName ) ) return result;
		var bank = AntLibrary.LoadBank( db, bankName );
		if ( bank is null ) return result;

		foreach ( var (clipName, alias) in ThirdPersonClips )
		{
			if ( result.ContainsKey( alias ) ) continue;
			var anim = bank.Objects.FirstOrDefault( o => o.Type.EndsWith( "AnimationAsset", StringComparison.Ordinal ) && !o.Get( "Additive", false )
				&& Regex.Replace( o.Name ?? "", @"\s*Anim(\[\d+\])?$", "" ).Equals( clipName, StringComparison.OrdinalIgnoreCase ) );
			if ( anim is null ) continue;
			try
			{
				if ( fp.Animations.Decode( anim ) is { Channels.Count: > 0 } clip ) result[alias] = clip;
			}
			catch ( Exception e )
			{
				Log.Trace( $"BF4: {info.Id} 3p clip {clipName}: {e.Message}" );
			}
		}
		return result;
	}

	// Every weapon bone's resting pose: the third person stand pose if the gun has one, else the first person IdlePose, else the bind pose.
	BonePose[] RestPose( AssetDatabase db, AntRig rig, int wepRoot, FirstPersonRig fp, AntClip standPose )
	{
		if ( standPose is not null )
			return ReRoot( rig.Sample( standPose, 0 ), wepRoot );

		var rest = rig.BindModel.ToArray();
		if ( fp is null || info.AntState is null ) return rest;

		var bank = AntLibrary.LoadBank( db, info.AntState );
		var anim = bank?.Objects.FirstOrDefault( o => o.Name == "IdlePose Anim" && !o.Get( "Additive", false ) );
		var clip = anim is null ? null : fp.Animations.Decode( anim );
		if ( clip is null || !fp.Rig.Index.TryGetValue( "Wep_Root", out var fpRoot ) ) return rest;

		var model = fp.Rig.Sample( clip, 0 );
		var toGun = model[fpRoot].Inverse();
		for ( int i = 0; i < rest.Length; i++ )
			if ( rig.Skeleton.BoneNames[i].StartsWith( "Wep_", StringComparison.OrdinalIgnoreCase ) && fp.Rig.Index.TryGetValue( rig.Skeleton.BoneNames[i], out var b ) )
				rest[i] = toGun.Then( model[b] );
		return rest;
	}

	static BonePose[] ReRoot( BonePose[] model, int root )
	{
		var inv = model[root].Inverse();
		return model.Select( p => inv.Then( p ) ).ToArray();
	}

	static BonePose[] ToLocal( AntRig rig, BonePose[] model )
	{
		var local = new BonePose[model.Length];
		for ( int i = 0; i < model.Length; i++ )
		{
			int p = rig.Skeleton.Parents[i];
			local[i] = p >= 0 ? model[p].Inverse().Then( model[i] ) : model[i];
		}
		return local;
	}

	static List<Transform> LocalTransforms( AntRig rig, BonePose[] model )
	{
		int n = model.Length;
		var world = new Transform[n];
		var result = new List<Transform>( n );
		for ( int b = 0; b < n; b++ )
		{
			var t = model[b].ToTransform();
			world[b] = new Transform( FrostbiteModelLoader.ConvertPosition( t.Translation ), FrostbiteModelLoader.ConvertRotation( t ) );
			int p = rig.Skeleton.Parents[b];
			result.Add( p >= 0 ? world[p].ToLocal( world[b] ) : world[b] );
		}
		return result;
	}
}
