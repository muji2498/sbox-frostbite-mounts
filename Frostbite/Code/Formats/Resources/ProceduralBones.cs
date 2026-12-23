using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Resources;

/// <summary>
/// What moves a mesh's procedural bones: its asset lists expressions that work each out from other bones as the game plays.
/// </summary>
public static class ProceduralBones
{
	// The kind of parameter that is a bone, by its index: the skeleton's bones first, then the mesh's procedural ones.
	const int BoneParameter = 4;

	/// <summary>
	/// The skeleton's bones that drive each of a mesh's procedural ones, directly or by way of other procedural bones.
	/// </summary>
	public static Dictionary<int, int[]> Drivers( AssetDatabase db, string mesh, int skeletonBones )
	{
		var direct = new Dictionary<int, HashSet<int>>();
		var asset = db.Ebx.ContainsKey( mesh ) ? db.GetPartition( mesh )?.Root : null;
		if ( asset?["SkinnedProceduralAnimation"] is not EbxObject animation ) return new();
		foreach ( var expression in animation.GetArray( "Expressions" ).Select( EbxObject.From ) )
		{
			if ( expression is null ) continue;
			var from = expression.GetArray( "RuntimeParameters" ).Select( EbxObject.From )
				.Where( p => p is not null && Convert.ToInt32( p["ParameterType"] ) == BoneParameter ).Select( p => Convert.ToInt32( p["IntValue"] ) ).ToList();
			foreach ( var bone in expression.GetArray( "BoneIndices" ).Select( Convert.ToInt32 ) )
			{
				if ( !direct.TryGetValue( bone, out var drivers ) ) direct[bone] = drivers = new();
				drivers.UnionWith( from );
			}
		}

		var result = new Dictionary<int, int[]>();
		foreach ( var bone in direct.Keys )
		{
			var seen = new HashSet<int> { skeletonBones + bone };
			var next = new Queue<int>( direct[bone] );
			while ( next.TryDequeue( out int driver ) )
				if ( seen.Add( driver ) && direct.TryGetValue( driver - skeletonBones, out var further ) )
					foreach ( int f in further ) next.Enqueue( f );
			var real = seen.Where( b => b >= 0 && b < skeletonBones ).ToArray();
			if ( real.Length > 0 ) result[bone] = real;
		}
		return result;
	}
}
