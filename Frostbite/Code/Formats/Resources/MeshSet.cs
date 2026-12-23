using System;
using System.Collections.Generic;

namespace Frostbite.Resources;

// Inside the namespace so these win over s&box's global vector types.

public enum MeshType
{
	Rigid = 0,
	Skinned = 1,
	Composite = 2,
}

public struct VertexElement
{
	public byte Usage;
	public byte Format;
	public byte Offset;
	public byte StreamIndex;
}

public sealed class MeshSetSection
{
	public string MaterialName;
	public int MaterialId;
	public uint PrimitiveCount;
	public uint StartIndex;
	public uint VertexOffset;
	public uint VertexCount;
	public byte VertexStride;
	public byte PrimitiveType;

	// Indexed three to a triangle: a triangle list (3), or a tessellated triangle patch (9) drawn here untessellated.
	public bool IsTriangles => PrimitiveType is 3 or 9;
	public byte BonesPerVertex;
	public ushort[] BoneList = Array.Empty<ushort>();
	public VertexElement[] Elements;
	public byte[] StreamStrides;
}

public sealed class MeshSetLod
{
	public MeshType Type;
	public string Name;
	public string ShortName;
	public uint IndexBufferSize;
	public uint VertexBufferSize;
	public int IndexBufferFormat;
	public Guid ChunkId;
	public uint InlineDataOffset;
	public byte[] InlineData;
	public List<MeshSetSection> Sections = new();
	// Skinned meshes: the skeleton's bones this LOD uses and, where the layout keeps them, the hashes of their names.
	public uint[] BoneIndexArray = Array.Empty<uint>();
	public uint[] BoneNameHashes = Array.Empty<uint>();
	// Composite meshes: one transform per part; vertices are stored in part space.
	public BoneTransform[] PartTransforms = Array.Empty<BoneTransform>();
	public List<byte>[] SubsetCategories = new List<byte>[5];
	// Vertex bone indices index the section's BoneList, not the skeleton.
	public bool BonesThroughSectionList;
}

/// <summary>
/// A MeshSet resource.
/// </summary>
public sealed class MeshSet
{
	public const uint ResType = 0x49B156D4;

	public Vector3 BoundsMin, BoundsMax;
	public string FullName;
	public string Name;
	public MeshType Type;
	public uint NameHash;
	// Skinned meshes, where the layout says: the bones of the skeleton and the mesh's own procedural ones.
	public ushort BoneCount;
	public ushort[] BoneIndices = Array.Empty<ushort>();
	// Composite meshes (newer layout): part transforms shared by all LODs.
	public BoneTransform[] PartTransforms = Array.Empty<BoneTransform>();
	public List<MeshSetLod> Lods = new();
}
