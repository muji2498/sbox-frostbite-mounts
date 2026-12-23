using System;
using Frostbite.Resources;

namespace FrostbiteMounts;

/// <summary>
/// Builds a ragdoll for meshes on a humanoid skeleton.
/// </summary>
static class FrostbiteRagdoll
{
	record Part( string Bone, string End, string Parent, float Mass, float Swing, float TwistMin, float TwistMax, float DefaultRadius );

	// Distances are meters (Frostbite units) for default radii.
	static readonly Part[] Humanoid =
	{
		new( "Hips",         "Spine1",        null,           12f,  0,   0,   0,  0.12f ),
		new( "Spine1",       "Neck",          "Hips",         20f,  30, -20,  20,  0.13f ),
		new( "Head",         "HeadEnd",       "Spine1",        5f,  45, -45,  45,  0.09f ),
		new( "LeftArm",      "LeftForeArm",   "Spine1",        3f,  85, -60,  60,  0.05f ),
		new( "LeftForeArm",  "LeftHand",      "LeftArm",       2f,  75, -30,  30,  0.04f ),
		new( "LeftHand",     null,            "LeftForeArm",   1f,  50, -30,  30,  0.035f ),
		new( "RightArm",     "RightForeArm",  "Spine1",        3f,  85, -60,  60,  0.05f ),
		new( "RightForeArm", "RightHand",     "RightArm",      2f,  75, -30,  30,  0.04f ),
		new( "RightHand",    null,            "RightForeArm",  1f,  50, -30,  30,  0.035f ),
		new( "LeftUpLeg",    "LeftLeg",       "Hips",          9f,  70, -20,  20,  0.075f ),
		new( "LeftLeg",      "LeftFoot",      "LeftUpLeg",     5f,  70,  -5,   5,  0.055f ),
		new( "LeftFoot",     "LeftToeBase",   "LeftLeg",     1.5f,  30, -10,  10,  0.04f ),
		new( "RightUpLeg",   "RightLeg",      "Hips",          9f,  70, -20,  20,  0.075f ),
		new( "RightLeg",     "RightFoot",     "RightUpLeg",    5f,  70,  -5,   5,  0.055f ),
		new( "RightFoot",    "RightToeBase",  "RightLeg",    1.5f,  30, -10,  10,  0.04f ),
	};

	const float Scale = 39.3701f;

	// Returns false if the skeleton isn't humanoid or the mesh doesn't cover enough of the body.
	public static bool TryBuild( ModelBuilder builder, Skeleton skeleton, IReadOnlyList<DecodedSection> sections,
		Func<Vector3, Vector3> convertPosition, Func<BoneTransform, Rotation> convertRotation )
	{
		var index = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < skeleton.BoneCount; i++ ) index.TryAdd( skeleton.BoneNames[i], i );

		foreach ( var p in Humanoid )
		{
			if ( !index.ContainsKey( p.Bone ) ) return false;
			if ( p.End is not null && !index.ContainsKey( p.End ) ) return false;
		}

		// Which ragdoll part moves each skeleton bone: nearest ancestor that is a part.
		var partOfBone = new int[skeleton.BoneCount];
		var partIndex = new Dictionary<int, int>();
		for ( int i = 0; i < Humanoid.Length; i++ ) partIndex[index[Humanoid[i].Bone]] = i;
		for ( int b = 0; b < skeleton.BoneCount; b++ )
		{
			int cur = b, found = -1;
			while ( cur >= 0 && found < 0 )
			{
				if ( partIndex.TryGetValue( cur, out var pi ) ) found = pi;
				cur = skeleton.Parents[cur];
			}
			partOfBone[b] = found;
		}

		// Capsule segments in model space (meters, Frostbite axes).
		var segStart = new Vector3[Humanoid.Length];
		var segEnd = new Vector3[Humanoid.Length];
		for ( int i = 0; i < Humanoid.Length; i++ )
		{
			var p = Humanoid[i];
			segStart[i] = skeleton.ModelPose[index[p.Bone]].Translation;
			segEnd[i] = p.End is not null ? skeleton.ModelPose[index[p.End]].Translation : HandEnd( skeleton, index, p.Bone );
		}

		// The pelvis capsule spans the hips rather than running up the spine.
		int hips = Array.FindIndex( Humanoid, p => p.Bone == "Hips" );
		segStart[hips] = skeleton.ModelPose[index["LeftUpLeg"]].Translation;
		segEnd[hips] = skeleton.ModelPose[index["RightUpLeg"]].Translation;

		// Measure each part's thickness from the vertices it carries.
		var distSum = new double[Humanoid.Length];
		var distCount = new int[Humanoid.Length];
		foreach ( var s in sections )
		{
			if ( s.BoneIndices is null ) continue;
			for ( int v = 0; v < s.Positions.Length; v++ )
			{
				int bone = s.BoneIndices[v * 4];
				if ( (bone & 0x8000) != 0 || bone >= skeleton.BoneCount || s.BoneWeights[v * 4] < 128 ) continue;
				int part = partOfBone[bone];
				if ( part < 0 ) continue;
				distSum[part] += DistanceToSegment( s.Positions[v], segStart[part], segEnd[part] );
				distCount[part]++;
			}
		}

		// Only ragdoll meshes that are (mostly) a whole body.
		int covered = 0;
		for ( int i = 0; i < Humanoid.Length; i++ ) if ( distCount[i] >= 20 ) covered++;
		if ( covered < 10 ) return false;

		var surface = Surface.FindByName( "flesh" );

		var bodyTransforms = new Transform[Humanoid.Length];
		for ( int i = 0; i < Humanoid.Length; i++ )
		{
			var p = Humanoid[i];
			var pose = skeleton.ModelPose[index[p.Bone]];
			var bodyTx = new Transform( convertPosition( pose.Translation ), convertRotation( pose ) );
			bodyTransforms[i] = bodyTx;

			float radius = distCount[i] >= 20 ? (float)(distSum[i] / distCount[i]) * 0.85f : p.DefaultRadius;
			radius = Math.Clamp( radius, p.DefaultRadius * 0.5f, p.DefaultRadius * 1.8f ) * Scale;

			var a = bodyTx.PointToLocal( convertPosition( segStart[i] ) );
			var b = bodyTx.PointToLocal( convertPosition( segEnd[i] ) );

			// Capsules are measured from the bone line out, so pull the ends in by the radius.
			var axis = b - a;
			float len = axis.Length;
			if ( len > radius * 2 )
			{
				var dir = axis / len;
				a += dir * radius * 0.5f;
				b -= dir * radius * 0.5f;
			}

			var body = builder.AddBody( p.Mass, surface, skeleton.BoneNames[index[p.Bone]] );
			body.AddCapsule( new Capsule( a, b, radius ) );
		}

		for ( int i = 0; i < Humanoid.Length; i++ )
		{
			var p = Humanoid[i];
			if ( p.Parent is null ) continue;
			int parent = Array.FindIndex( Humanoid, x => x.Bone == p.Parent );

			// Joint sits at the child's bone origin, twist axis (X) along the child's limb.
			var pivot = convertPosition( segStart[i] );
			if ( p.Bone is "Spine1" or "Head" ) pivot = convertPosition( skeleton.ModelPose[index[p.Bone]].Translation );
			var along = convertPosition( segEnd[i] ) - convertPosition( skeleton.ModelPose[index[p.Bone]].Translation );
			var frameRot = along.LengthSquared > 1e-4f ? Rotation.LookAt( along.Normal ) : bodyTransforms[i].Rotation;
			var frameWorld = new Transform( pivot, frameRot );

			var frame1 = bodyTransforms[parent].ToLocal( frameWorld );
			var frame2 = bodyTransforms[i].ToLocal( frameWorld );

			builder.AddBallJoint( parent, i, frame1, frame2, false )
				.WithSwingLimit( p.Swing )
				.WithTwistLimit( p.TwistMin, p.TwistMax );
		}

		return true;
	}

	// Hands have no end bone in the main chain: use the middle finger base, or extend the forearm.
	static Vector3 HandEnd( Skeleton skeleton, Dictionary<string, int> index, string hand )
	{
		var start = skeleton.ModelPose[index[hand]].Translation;
		if ( index.TryGetValue( hand + "Middle1", out var mid ) )
		{
			var m = skeleton.ModelPose[mid].Translation;
			if ( Vector3.DistanceBetween( m, start ) > 0.02f ) return m;
		}

		var forearm = skeleton.ModelPose[skeleton.Parents[index[hand]]].Translation;
		var dir = start - forearm;
		return dir.LengthSquared > 1e-6f ? start + dir.Normal * 0.09f : start;
	}

	static double DistanceToSegment( Vector3 p, Vector3 a, Vector3 b )
	{
		var ab = b - a;
		float t = ab.LengthSquared > 1e-8f ? Math.Clamp( Vector3.Dot( p - a, ab ) / ab.LengthSquared, 0, 1 ) : 0;
		return Vector3.DistanceBetween( p, a + ab * t );
	}
}
