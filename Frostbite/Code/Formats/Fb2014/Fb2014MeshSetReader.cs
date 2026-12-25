using Frostbite.Fb2013;

namespace Frostbite.Fb2014;

/// <summary>
/// The 2014 MeshSet layout: 2013's with room for another LOD, another list of sections, and no adjacency buffers.
/// </summary>
public sealed class Fb2014MeshSetReader : Fb2013MeshSetReader
{
	protected override SetLayout Set => new( FullName: 88, Name: 96, NameHash: 104, Type: 108, LodCount: 116 );
	protected override int MaxLods => 7;

	protected override LodLayout Lod => new( Chunk: 16, InlineOffset: 32, Name: 44, ShortName: 52, Bones: 72 );
	protected override int SubsetCategoryCount => 5;

	protected override SectionLayout Section => new( Material: 8, MaterialId: 16, Draw: 24, BonesPerVertex: 42, BoneCount: 43, WideBoneCount: false,
		BoneList: 44, Declarations: 52, DeclarationCount: 1, Streams: 4, Unread: 64 );
}
