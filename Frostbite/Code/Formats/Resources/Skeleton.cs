using System;
using System.Collections.Generic;
using Frostbite.Ebx;

namespace Frostbite.Resources;

// Inside the namespace so these win over s&box's global vector types.

public struct BoneTransform
{
	public Vector3 Right, Up, Forward, Translation;

	public static BoneTransform From( EbxObject lt )
	{
		static Vector3 V( EbxObject o ) => o is null ? Vector3.Zero : new Vector3( o.Get<float>( "x" ), o.Get<float>( "y" ), o.Get<float>( "z" ) );
		return new BoneTransform
		{
			Right = V( lt?.GetObject( "right" ) ),
			Up = V( lt?.GetObject( "up" ) ),
			Forward = V( lt?.GetObject( "forward" ) ),
			Translation = V( lt?.GetObject( "trans" ) ),
		};
	}
}

/// <summary>
/// A skeleton asset: bone names, parents and bind pose.
/// </summary>
public sealed class Skeleton
{
	public string Name;
	public string[] BoneNames;
	public int[] Parents;
	public BoneTransform[] ModelPose;

	// What a mesh knows the bones by.
	public uint[] NameHashes;

	public int BoneCount => BoneNames.Length;

	public static Skeleton FromEbx( string name, EbxObject root )
	{
		if ( root is null || root.Type != "SkeletonAsset" ) return null;

		var names = root.GetArray( "BoneNames" );
		var hierarchy = root.GetArray( "Hierarchy" );
		var pose = root.GetArray( "ModelPose" );
		if ( names.Count == 0 || hierarchy.Count != names.Count || pose.Count != names.Count ) return null;

		var s = new Skeleton
		{
			Name = name,
			BoneNames = new string[names.Count],
			Parents = new int[names.Count],
			ModelPose = new BoneTransform[names.Count],
			NameHashes = new uint[names.Count],
		};

		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < names.Count; i++ )
		{
			// Bone names must be unique in s&box.
			var n = names[i] as string;
			s.NameHashes[i] = ShaderBlockDepot.HashName( n ?? "" );
			if ( string.IsNullOrEmpty( n ) ) n = $"bone_{i}";
			if ( !seen.Add( n ) ) { n = $"{n}_{i}"; seen.Add( n ); }

			s.BoneNames[i] = n;
			int parent = Convert.ToInt32( hierarchy[i] );
			s.Parents[i] = parent < i ? parent : -1; // parents always precede children
			s.ModelPose[i] = BoneTransform.From( pose[i] as EbxObject );
		}

		return s;
	}
}
