using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Resources;

namespace Frostbite.Fb2013;

/// <summary>
/// How a building or a wall comes apart, from its Havok Destruction resource: a breakable body whose shape has a child for each piece,
/// and a list of where they touch. The body the server has, after it, has the same pieces.
/// </summary>
/// <remarks>Adapted from Rime's HkDestruction.</remarks>
public sealed class StructureReader : IStructureReader
{
	const uint ResourceType = 0x4864737B;

	// The resource's own header: arrays with a byte for each piece that says which of the materials it's made of, and the materials.
	const int PieceMaterialsAt = 28, MaterialsAt = 40;

	// Of a body, its shape; of a shape, its children, what's attached to it, each a key and an object, and the number of its piece.
	const int ShapeAt = 12, ChildrenAt = 64, PropertiesAt = 80, NumberAt = 92;
	const int ChildSize = 48, ChildShapeAt = 32, PropertySize = 8;

	const int LinkSize = 64, LinkAreaAt = 48, LinkFirstAt = 52, LinkSecondAt = 56;

	// What a piece falls apart into: the number of the cluster in the upper half, all ones for none, and the most pieces of it in the lower.
	const int DebrisAt = 32, NoDebris = 0xFFFF;

	public Structure Read( AssetDatabase db, string mesh )
	{
		if ( !mesh.EndsWith( "_mesh", StringComparison.OrdinalIgnoreCase ) || !db.Res.TryGetValue( $"{mesh[..^"_mesh".Length]}_physics_win32", out var res )
			|| res.ResType != ResourceType ) return null;
		var data = db.GetResData( res );
		if ( HavokImage.Read( data, res.ResMeta ) is not { } image ) return null;
		int body = image.Objects.FirstOrDefault( o => image.ClassOf( o ) == "hkdBreakableBody", -1 ), shape = body < 0 ? -1 : image.Pointer( body + ShapeAt );
		if ( shape < 0 ) return null;

		var (children, count) = image.List( shape + ChildrenAt );
		var shapes = Enumerable.Range( 0, count ).Select( i => image.Pointer( children + i * ChildSize + ChildShapeAt ) ).ToArray();
		var numbers = new Dictionary<int, int>();
		foreach ( int child in shapes.Where( s => s >= 0 ) ) numbers[child] = image.Int( child + NumberAt );
		if ( numbers.Count == 0 || numbers.Values.Any( n => n < 0 || n >= count ) ) return null;

		var pieces = new StructurePiece[count];
		foreach ( var (child, number) in numbers )
		{
			uint debris = Attached( image, child, "hkdDebrisFracture" ) is >= 0 and var fracture ? image.UInt( fracture + DebrisAt ) : uint.MaxValue;
			int cluster = (int)(debris >> 16);
			pieces[number] = new StructurePiece( MaterialOf( data, number ), cluster == NoDebris ? -1 : cluster, (int)(debris & 0xFFFF) );
		}

		var links = new List<StructureLink>();
		if ( Attached( image, shape, "hkdBreakableShapeConnectionList" ) is >= 0 and var list )
		{
			var (at, linkCount) = image.List( list + 8 );
			for ( int l = at; l < at + linkCount * LinkSize; l += LinkSize )
				if ( numbers.TryGetValue( image.Pointer( l + LinkFirstAt ), out int a ) && numbers.TryGetValue( image.Pointer( l + LinkSecondAt ), out int b ) )
					links.Add( new StructureLink( a, b, image.Float( l + LinkAreaAt ) ) );
		}
		return new Structure( pieces, links );
	}

	// The object of a class attached to a shape, -1 for none.
	static int Attached( HavokImage image, int shape, string name )
	{
		var (at, count) = image.List( shape + PropertiesAt );
		return Enumerable.Range( 0, count ).Select( i => image.Pointer( at + i * PropertySize + 4 ) ).FirstOrDefault( o => image.ClassOf( o ) == name, -1 );
	}

	static uint MaterialOf( byte[] data, int piece )
	{
		int count = BitConverter.ToInt32( data, PieceMaterialsAt ), at = BitConverter.ToInt32( data, PieceMaterialsAt + 4 );
		int materials = BitConverter.ToInt32( data, MaterialsAt ), first = BitConverter.ToInt32( data, MaterialsAt + 4 );
		return piece < count && data[at + piece] < materials ? BitConverter.ToUInt32( data, first + data[at + piece] * sizeof( uint ) ) : 0;
	}
}
