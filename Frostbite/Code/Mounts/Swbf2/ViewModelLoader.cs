using System;
using Frostbite;
using Frostbite.Ant;
using FrostbiteMounts.Bf4;
using FbPose = Frostbite.Ant.BonePose;

namespace FrostbiteMounts.Swbf2;

/// <summary>
/// A STAR WARS Battlefront II first person view model: the 1p hands and gun on the 1p skeleton, with the clips the
/// game's choosers pick for the weapon.
/// </summary>
sealed class ViewModelLoader( Swbf2WeaponInfo info ) : ResourceLoader<Mount>
{
	public static string ModelName( Swbf2WeaponInfo w ) => $"weapons/swbf2/{w.Id}_1p";

	// The clips the weapon model plays, by the choosers that pick them for a weapon; the first that has one wins.
	static readonly (string Clip, Func<string, bool> Chooser)[] Choosers =
	{
		("IdlePose", c => c == "Wep.IdlePose.Index"),
		("SprintPose", c => c == "Wep.SprintPose.Index"),
		("ZoomPose", c => c == "Wep.ZoomPose.Index"),
		("ZoomIn", c => c == "Wep.ZoomIn.Index"),
		("ZoomOut", c => c == "Wep.ZoomOut.Index"),
		("Deploy", c => c.StartsWith( "Wep.AttachmentDeploy.", StringComparison.Ordinal ) || c == "Wep.Deploy.Index"),
		("Undeploy", c => c == "Wep.Undeploy.Index"),
		("Fire", c => c.StartsWith( "Wep.", StringComparison.Ordinal ) && c.EndsWith( "SingleFire.Index", StringComparison.Ordinal )),
		("OverheatEnter", c => c.StartsWith( "1P.", StringComparison.Ordinal ) && c.EndsWith( ".Overheat.Enter.Index", StringComparison.Ordinal )),
		("OverheatExit", c => c.StartsWith( "1P.", StringComparison.Ordinal ) && c.EndsWith( ".Overheat.Exit.Index", StringComparison.Ordinal )),
	};

	protected override object Load()
	{
		var db = Host.Database;
		var rig = db is null ? null : FirstPersonRig.Get( db );
		if ( rig is null || info.Mesh1p is null || info.AntWeapon == Guid.Empty ) return Model.Error;

		try
		{
			return Build( db, rig );
		}
		catch ( Exception e )
		{
			Log.Warning( $"SWBF2: failed to build view model for {info.Id}: {e.Message}" );
			return Model.Error;
		}
	}

	Model Build( AssetDatabase db, FirstPersonRig fp )
	{
		var rig = fp.Rig;
		var skeleton = rig.Skeleton;
		using var materialScope = FrostbiteMaterials.BuildScope();
		var builder = Model.Builder.WithName( Path );

		for ( int i = 0; i < skeleton.BoneCount; i++ )
		{
			int parent = skeleton.Parents[i];
			builder.AddBone( skeleton.BoneNames[i], FrostbiteModelLoader.ConvertPosition( skeleton.ModelPose[i].Translation ),
				FrostbiteModelLoader.ConvertRotation( skeleton.ModelPose[i] ), parent >= 0 ? skeleton.BoneNames[parent] : null );
		}

		// The hands are skinned to the 1p skeleton itself; the gun to the weapon skeleton, whose bones the 1p one shares by name.
		if ( fp.Hands is not null )
			GunMesh.Add( Host, db, builder, Path, fp.Hands, bone => bone < skeleton.BoneCount ? bone : -1, 0, null );

		var weaponMap = new int[fp.WeaponSkeleton.BoneCount];
		for ( int i = 0; i < weaponMap.Length; i++ )
			weaponMap[i] = rig.Index.TryGetValue( fp.WeaponSkeleton.BoneNames[i], out var b ) ? b : -1;
		int wepRoot = rig.Index.TryGetValue( "Wep_Root", out var root ) ? root : 0;
		GunMesh.Add( Host, db, builder, Path, info.Mesh1p, bone => bone < weaponMap.Length && weaponMap[bone] >= 0 ? weaponMap[bone] : wepRoot, wepRoot, null );

		// Without its idle pose the arms would stand in their bind pose: the bare gun does better.
		if ( !AddClips( fp, builder ) ) return Model.Error;
		return materialScope.Anchor( builder.Create() );
	}

	bool AddClips( FirstPersonRig fp, ModelBuilder builder )
	{
		var library = fp.Animations;
		var picked = library.WeaponClips( info.AntWeapon );
		var clips = new Dictionary<string, AntClip>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (name, chooser) in Choosers )
		{
			foreach ( var (chooserName, controllers) in picked )
			{
				if ( clips.ContainsKey( name ) || !chooser( chooserName ) ) continue;
				// A chooser also reaches the poses its clip is blended against: those aren't what it plays. A quick variant only holds
				// the clip's end.
				foreach ( var controller in controllers.Where( c => c.Name is { } n && !n.Contains( "(Subtractive)" ) && !(n.EndsWith( "_Pose", StringComparison.Ordinal ) && name != "IdlePose") )
					.OrderBy( c => c.Name.EndsWith( "Quick", StringComparison.Ordinal ) ) )
				{
					AntClip clip;
					try { clip = library.Decode( controller ); }
					catch ( Exception e ) { Log.Trace( $"SWBF2: {info.Id} clip {controller.Name}: {e.Message}" ); continue; }
					if ( clip is null || clip.Channels.Count == 0 ) continue;
					clip.Name = name;
					clips[name] = clip;
					break;
				}
			}
		}
		if ( !clips.TryGetValue( "IdlePose", out var idle ) ) return false;

		var rig = fp.Rig;
		var baseLocal = rig.LocalAt( idle );
		int camera = rig.Index.TryGetValue( "CameraJoint", out var c ) ? c : -1;

		// An overheat vents in, then out: the weapon's reload. (Its clip reloads are the active cooling, which isn't modelled.)
		var emits = clips.Where( kv => !kv.Key.StartsWith( "Overheat", StringComparison.Ordinal ) ).Select( kv => (kv.Key, new[] { kv.Value }) ).ToList();
		var vent = new[] { "OverheatEnter", "OverheatExit" }.Where( clips.ContainsKey ).Select( n => clips[n] ).ToArray();
		if ( vent.Length > 0 ) emits.Add( ("Reload", vent) );

		foreach ( var (name, parts) in emits )
		{
			bool still = parts.All( p => p.FrameCount <= 1 );
			var anim = builder.AddAnimation( name, parts[0].Fps ).WithLooping( still || name.EndsWith( "Pose", StringComparison.Ordinal ) );
			foreach ( var clip in parts )
			{
				int frames = Math.Max( clip.FrameCount, 2 );
				for ( int f = 0; f < frames; f++ )
				{
					var local = baseLocal.ToArray();
					rig.ApplyLocal( clip, still ? 0 : f, local );
					var model = rig.ToModel( local );

					// Re-root on the eye: the camera sits at the origin looking down +X.
					if ( camera >= 0 )
					{
						var inv = model[camera].Inverse();
						for ( int b = 0; b < model.Length; b++ ) model[b] = inv.Then( model[b] );
					}
					anim.AddFrame( LocalTransforms( rig, model ) );
				}
			}
		}
		return true;
	}

	// s&box takes animation frames parent-relative, in its own axes.
	static List<Transform> LocalTransforms( AntRig rig, FbPose[] model )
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

	/// <summary>Where the gun's tip sits on Wep_Root, in the model's units: the weapon skeleton is every gun's, so its muzzle bone isn't this one's.</summary>
	public static Vector3? Muzzle( AssetDatabase db, string mesh1p )
	{
		var fp = FirstPersonRig.Get( db );
		if ( fp is null || !fp.Rig.Index.TryGetValue( "Wep_Root", out var root ) ) return null;
		var tip = GunMesh.Muzzle( db, mesh1p, Array.Empty<Bf4WeaponInfo.Part>(), p => p.Mesh );
		var bind = fp.Rig.BindModel[root].ToTransform();
		var bone = new Transform( FrostbiteModelLoader.ConvertPosition( bind.Translation ), FrostbiteModelLoader.ConvertRotation( bind ) );
		return bone.PointToLocal( tip );
	}
}
