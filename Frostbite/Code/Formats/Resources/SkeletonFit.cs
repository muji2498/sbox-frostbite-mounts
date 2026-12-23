using System;
using System.Collections.Generic;
using System.Linq;

namespace Frostbite.Resources;

// Inside the namespace so these win over s&box's global vector types.

/// <summary>
/// How well skeletons suit a skinned mesh, which doesn't say which is its own: by the names it knows its bones by, where
/// its layout keeps them, and by how closely their bones follow what's weighted to them.
/// </summary>
public sealed class SkeletonFit
{
	const int MaxSamples = 2000;

	readonly (uint Bone, uint Name)[] _named;
	readonly List<(int Bone, Vector3 Position, float Weight)> _samples = new();
	readonly HashSet<int> _used = new();
	// What's weighted to each procedural bone.
	readonly Dictionary<int, List<(Vector3 Position, float Weight)>> _procedural = new();

	/// <summary>Whether the mesh names its bones.</summary>
	public bool IsNamed => _named.Length > 0;

	/// <summary>The highest bone of the skeleton the mesh is weighted to, -1 for none.</summary>
	public int MaxBone { get; } = -1;

	/// <summary>How many bones the mesh has beyond its skeleton's, which the game works out as it plays.</summary>
	public int ProceduralBones { get; }

	public SkeletonFit( MeshSetLod lod, IReadOnlyCollection<DecodedSection> sections )
	{
		_named = lod.BoneIndexArray.Zip( lod.BoneNameHashes ).ToArray();
		// Not every LOD lists them, and one that does may have some its vertices don't use: whichever says the most is right.
		ProceduralBones = lod.BoneIndexArray.Count( b => (b & DecodedSection.ProceduralBone) != 0 );

		int step = Math.Max( 1, sections.Sum( s => s.Positions.Length ) / MaxSamples );
		foreach ( var section in sections )
		{
			if ( section.BoneIndices is null ) continue;
			for ( int k = 0; k < section.BoneIndices.Length; k++ )
			{
				int bone = section.BoneIndices[k];
				if ( section.BoneWeights[k] == 0 ) continue;
				if ( (bone & DecodedSection.ProceduralBone) != 0 )
				{
					bone &= ~DecodedSection.ProceduralBone;
					ProceduralBones = Math.Max( ProceduralBones, bone + 1 );
					if ( !_procedural.TryGetValue( bone, out var held ) ) _procedural[bone] = held = new();
					held.Add( (section.Positions[k / 4], section.BoneWeights[k]) );
					continue;
				}
				MaxBone = Math.Max( MaxBone, bone );
				_used.Add( bone );
				if ( k / 4 % step == 0 ) _samples.Add( (bone, section.Positions[k / 4], section.BoneWeights[k]) );
			}
		}
	}

	/// <summary>
	/// How many of the bones the mesh names the skeleton has in the same places; none unless it's most of them, as
	/// unrelated skeletons share common names.
	/// </summary>
	public int NamesShared( Skeleton skeleton )
	{
		int shared = _named.Count( b => b.Bone < skeleton.BoneCount && skeleton.NameHashes[b.Bone] == b.Name );
		return shared * 2 > _named.Length ? shared : 0;
	}

	/// <summary>
	/// How far the mesh's vertices are from the bones they're weighted to, on average, in meters: each from the nearest of
	/// the lines from its bone to that bone's children.
	/// </summary>
	public float Distance( Skeleton skeleton )
	{
		var children = ChildrenOf( skeleton );
		float sum = 0, weights = 0;
		foreach ( var (bone, position, weight) in _samples )
		{
			sum += Distance( skeleton, children, bone, position ) * weight;
			weights += weight;
		}
		return weights > 0 ? sum / weights : 0;
	}

	/// <summary>
	/// The bone of the skeleton to hold each procedural one the mesh is weighted to: of those that drive it, or that the mesh
	/// is weighted to where that isn't known, the one closest to what it holds.
	/// </summary>
	public Dictionary<int, int> Holders( Skeleton skeleton, IReadOnlyDictionary<int, int[]> drivers )
	{
		var children = ChildrenOf( skeleton );
		var holders = new Dictionary<int, int>();
		foreach ( var (bone, held) in _procedural )
		{
			var choices = drivers.TryGetValue( bone, out var driving ) ? driving : _used.Where( b => b < skeleton.BoneCount );
			holders[bone] = choices.DefaultIfEmpty( 0 ).MinBy( b => held.Sum( v => Distance( skeleton, children, b, v.Position ) * v.Weight ) );
		}
		return holders;
	}

	static ILookup<int, int> ChildrenOf( Skeleton skeleton ) => Enumerable.Range( 0, skeleton.BoneCount ).ToLookup( b => skeleton.Parents[b] );

	static float Distance( Skeleton skeleton, ILookup<int, int> children, int bone, Vector3 position )
	{
		var from = skeleton.ModelPose[bone].Translation;
		float nearest = (position - from).LengthSquared;
		foreach ( int child in children[bone] )
		{
			var line = skeleton.ModelPose[child].Translation - from;
			float along = line.LengthSquared < 1e-9f ? 0 : Math.Clamp( Vector3.Dot( position - from, line ) / line.LengthSquared, 0, 1 );
			nearest = Math.Min( nearest, (position - from - line * along).LengthSquared );
		}
		return MathF.Sqrt( nearest );
	}
}
