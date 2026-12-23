using Frostbite.IO;
using Frostbite.Resources;

namespace Frostbite.Fb2017;

/// <summary>
/// The late Frostbite 3 MeshSet layout.
/// </summary>
public sealed class Fb2017MeshSetReader : MeshSetReader
{
	protected override SetLayout Set => new( FullName: 88, Name: 96, NameHash: 104, Type: 108, LodCount: 144 );

	protected override SectionLayout Section => new( Material: 16, MaterialId: 24, Draw: 32, BonesPerVertex: 64, BoneCount: 66, WideBoneCount: true,
		BoneList: 68, Declarations: 84, DeclarationCount: 2, Streams: 16 );

	protected override int SubsetCategoryCount => 5;
	protected override bool BonesThroughSectionList => false;

	// Two counts and a list, after the set's header where the mesh has bones or parts: the skeleton's bones, the bones the
	// mesh uses and which those are; or the parts, a count that isn't used and the parts' transforms.
	protected override void ReadSetBones( ByteView file, MeshSet mesh )
	{
		const int Counts = 148, List = 152;
		if ( mesh.Type is not (MeshType.Skinned or MeshType.Composite) ) return;

		int first = file.U16( Counts ), second = file.U16( Counts + 2 );
		if ( mesh.Type == MeshType.Skinned ) mesh.BoneCount = (ushort)first;
		if ( first == 0 && second == 0 || file.I64( List ) is not (not 0 and var list) ) return;

		if ( mesh.Type == MeshType.Composite ) mesh.PartTransforms = Transforms( file, list, first );
		else mesh.BoneIndices = file.Array( list, second, 2, ( f, p ) => f.U16( p ) );
	}

	protected override void ReadLodBones( ByteView file, long at, MeshSetLod lod )
	{
		if ( lod.Type == MeshType.Skinned ) lod.BoneIndexArray = Words( file, file.I64( at + 4 ), file.I32( at ) );
	}
}
