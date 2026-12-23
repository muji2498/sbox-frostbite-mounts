using Frostbite.IO;
using Frostbite.Resources;

namespace Frostbite.Fb2013;

/// <summary>
/// The early Frostbite 3 MeshSet layout.
/// </summary>
public sealed class Fb2013MeshSetReader : MeshSetReader
{
	protected override SetLayout Set => new( FullName: 80, Name: 88, NameHash: 96, Type: 100, LodCount: 108 );

	protected override SectionLayout Section => new( Material: 8, MaterialId: 16, Draw: 20, BonesPerVertex: 38, BoneCount: 39, WideBoneCount: false,
		BoneList: 40, Declarations: 48, DeclarationCount: 1, Streams: 4 );

	protected override int SubsetCategoryCount => 4;
	protected override bool BonesThroughSectionList => true;

	// A count and two lists: a skinned LOD's bones and the hashes of their names, a composite one's part bounds and transforms.
	protected override void ReadLodBones( ByteView file, long at, MeshSetLod lod )
	{
		if ( lod.Type is not (MeshType.Skinned or MeshType.Composite) ) return;

		int count = file.I32( at );
		long first = file.I64( at + 4 ), second = file.I64( at + 12 );
		if ( lod.Type == MeshType.Composite )
		{
			lod.PartTransforms = Transforms( file, second, count );
			return;
		}
		lod.BoneIndexArray = Words( file, first, count );
		lod.BoneNameHashes = Words( file, second, count );
	}
}
