using System;
using Frostbite;
using Frostbite.Resources;

namespace FrostbiteMounts;

/// <summary>
/// A skeleton a mesh is rebuilt on so another model can wear it.
/// </summary>
interface IModelRig
{
	// The skeleton the mesh is skinned to; null finds one as for any other mesh.
	Skeleton SkeletonFor( AssetDatabase db, int maxUsedBone );

	// Adds the skeleton's bones in the wearer's terms; false adds them as they are.
	bool AddBones( ModelBuilder builder, Skeleton skeleton, Func<Vector3, Vector3> position, Func<BoneTransform, Rotation> rotation );
}
