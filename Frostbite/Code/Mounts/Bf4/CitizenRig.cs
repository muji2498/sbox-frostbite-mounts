using System;
using Frostbite.Resources;

namespace FrostbiteMounts.Bf4;

/// <summary>
/// A Frostbite soldier's skeleton in the citizen's terms, so a soldier mesh can be bone merged onto an animated citizen.
/// Bones the citizen has take its names, and its axes swung to lie along the soldier's own bones, so they turn as the citizen's do
/// from the soldier's pose. The rest keep their names and follow their parents.
/// </summary>
sealed class CitizenRig : IModelRig
{
	public const string ModelPath = "models/citizen_human/human.vmdl";

	// The skeleton every part of a soldier is skinned to, in the pose its meshes were made in.
	const string SoldierSkeleton = "animations/skeletons/warsawantske01";

	static readonly CitizenRig Rig = new();

	/// <summary>A soldier's mesh rigged to be bone merged onto a citizen, at <see cref="PathOf"/>.</summary>
	public static FrostbiteModelLoader Loader( string mesh ) => FrostbiteModelLoader.Rigged( mesh, PathOf( mesh ), Rig );

	public static string PathOf( string mesh ) => $"{mesh}_citizen.vmdl";

	public static Skeleton Soldier( Frostbite.AssetDatabase db ) =>
		db.Ebx.ContainsKey( SoldierSkeleton ) && db.GetPartition( SoldierSkeleton )?.Root is { } root ? Skeleton.FromEbx( SoldierSkeleton, root ) : null;

	Skeleton IModelRig.SkeletonFor( Frostbite.AssetDatabase db, int maxUsedBone ) => Soldier( db ) is { } soldier && soldier.BoneCount > maxUsedBone ? soldier : null;

	bool IModelRig.AddBones( ModelBuilder builder, Skeleton skeleton, Func<Vector3, Vector3> position, Func<BoneTransform, Rotation> rotation ) =>
		Fits( skeleton ) && AddBones( builder, skeleton, position, rotation );

	// The bone each bone points at, in citizen names. One with none takes its parent's swing.
	static readonly Dictionary<string, string> Aims = new()
	{
		["pelvis"] = "spine_0", ["spine_0"] = "spine_1", ["spine_1"] = "spine_2", ["spine_2"] = "neck_0", ["neck_0"] = "head",
		["clavicle_L"] = "arm_upper_L", ["arm_upper_L"] = "arm_lower_L", ["arm_lower_L"] = "hand_L", ["hand_L"] = "finger_middle_0_L",
		["clavicle_R"] = "arm_upper_R", ["arm_upper_R"] = "arm_lower_R", ["arm_lower_R"] = "hand_R", ["hand_R"] = "finger_middle_0_R",
		["leg_upper_L"] = "leg_lower_L", ["leg_lower_L"] = "ankle_L", ["ankle_L"] = "ball_L",
		["leg_upper_R"] = "leg_lower_R", ["leg_lower_R"] = "ankle_R", ["ankle_R"] = "ball_R",
	};

	// Soldier bone, citizen bone.
	static readonly Dictionary<string, string> Names = Build();

	static Dictionary<string, string> Build()
	{
		var names = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase )
		{
			["Hips"] = "pelvis", ["Spine"] = "spine_0", ["Spine1"] = "spine_1", ["Spine2"] = "spine_2", ["Neck"] = "neck_0", ["Head"] = "head",
		};
		foreach ( var (side, s) in new[] { ("Left", "L"), ("Right", "R") } )
		{
			names[$"{side}Shoulder"] = $"clavicle_{s}";
			names[$"{side}Arm"] = $"arm_upper_{s}";
			names[$"{side}ForeArm"] = $"arm_lower_{s}";
			names[$"{side}Hand"] = $"hand_{s}";
			names[$"{side}UpLeg"] = $"leg_upper_{s}";
			names[$"{side}Leg"] = $"leg_lower_{s}";
			names[$"{side}Foot"] = $"ankle_{s}";
			names[$"{side}ToeBase"] = $"ball_{s}";
			for ( int k = 1; k <= 3; k++ ) names[$"{side}HandThumb{k}"] = $"finger_thumb_{k - 1}_{s}";
			foreach ( var finger in new[] { "Index", "Middle", "Ring", "Pinky" } )
			{
				var lower = finger.ToLowerInvariant();
				names[$"{side}Hand{finger}0"] = $"finger_{lower}_meta_{s}";
				for ( int k = 1; k <= 3; k++ ) names[$"{side}Hand{finger}{k}"] = $"finger_{lower}_{k - 1}_{s}";
			}
		}
		// Each finger joint points at the next.
		foreach ( var s in new[] { "L", "R" } )
		{
			Aims[$"finger_thumb_0_{s}"] = $"finger_thumb_1_{s}";
			Aims[$"finger_thumb_1_{s}"] = $"finger_thumb_2_{s}";
			foreach ( var finger in new[] { "index", "middle", "ring", "pinky" } )
			{
				Aims[$"finger_{finger}_meta_{s}"] = $"finger_{finger}_0_{s}";
				Aims[$"finger_{finger}_0_{s}"] = $"finger_{finger}_1_{s}";
				Aims[$"finger_{finger}_1_{s}"] = $"finger_{finger}_2_{s}";
			}
		}
		return names;
	}

	/// <summary>Whether a skeleton is a soldier's this can rig.</summary>
	public static bool Fits( Skeleton skeleton ) => skeleton is not null && Array.IndexOf( skeleton.BoneNames, "Hips" ) >= 0 && Array.IndexOf( skeleton.BoneNames, "LeftHand" ) >= 0;

	/// <summary>
	/// Adds the soldier's bones in model space, renamed and posed for the citizen. False when the citizen isn't there to rig to.
	/// </summary>
	public static bool AddBones( ModelBuilder builder, Skeleton skeleton, Func<Vector3, Vector3> position, Func<BoneTransform, Rotation> rotation )
	{
		var citizen = Model.Load( ModelPath );
		if ( citizen is null || citizen.IsError ) return false;

		int count = skeleton.BoneCount;
		var at = new Vector3[count];
		var own = new Rotation[count];
		var index = new Dictionary<string, int>();
		for ( int i = 0; i < count; i++ )
		{
			at[i] = position( skeleton.ModelPose[i].Translation );
			own[i] = rotation( skeleton.ModelPose[i] );
			if ( Names.TryGetValue( skeleton.BoneNames[i], out var name ) ) index.TryAdd( name, i );
		}

		// A citizen bone is in model space already.
		Transform? Citizen( string name ) => citizen.Bones.HasBone( name ) ? citizen.Bones.GetBone( name ).LocalTransform : null;

		// Parents come before children, so a bone's parent is swung before it is.
		var swing = new Rotation[count];
		var bind = new Rotation[count];
		for ( int i = 0; i < count; i++ )
		{
			int parent = skeleton.Parents[i];
			var inherited = parent >= 0 ? swing[parent] : Rotation.Identity;
			swing[i] = inherited;
			bind[i] = own[i];

			if ( !Names.TryGetValue( skeleton.BoneNames[i], out var name ) || Citizen( name ) is not { } mine ) continue;

			if ( Aims.TryGetValue( name, out var aim ) && index.TryGetValue( aim, out var target ) && Citizen( aim ) is { } theirs )
			{
				var from = (theirs.Position - mine.Position).Normal;
				var to = (at[target] - at[i]).Normal;
				if ( from.LengthSquared > 0.5f && to.LengthSquared > 0.5f ) swing[i] = Rotation.FromToRotation( from, to );
			}
			bind[i] = swing[i] * mine.Rotation;
		}

		for ( int i = 0; i < count; i++ )
		{
			int parent = skeleton.Parents[i];
			builder.AddBone( NameOf( skeleton.BoneNames[i] ), at[i], bind[i], parent >= 0 ? NameOf( skeleton.BoneNames[parent] ) : null );
		}
		return true;
	}

	static string NameOf( string bone ) => Names.TryGetValue( bone, out var name ) ? name : bone;
}
