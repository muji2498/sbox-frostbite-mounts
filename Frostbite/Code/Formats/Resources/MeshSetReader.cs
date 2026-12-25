using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.IO;

namespace Frostbite.Resources;

// Inside the namespace so these win over s&box's global vector types.

/// <summary>
/// What every MeshSet layout shares. A layout says where its fields are; places in the file are 64 bit.
/// </summary>
public abstract class MeshSetReader : IMeshSetReader
{
	protected const int VectorSize = 16, TransformSize = VectorSize * 4;

	const int LodOffsets = VectorSize * 2;
	const int MaxElements = 16, ElementSize = 4;

	/// <summary>Where the set's header has its fields.</summary>
	protected readonly record struct SetLayout( int FullName, int Name, int NameHash, int Type, int LodCount );

	/// <summary>
	/// Where a section has its fields. Its vertex declarations are the last of them, but for some
	/// that aren't read, <paramref name="Unread"/> bytes long.
	/// </summary>
	protected readonly record struct SectionLayout( int Material, int MaterialId, int Draw, int BonesPerVertex, int BoneCount, bool WideBoneCount,
		int BoneList, int Declarations, int DeclarationCount, int Streams, int Unread = 68 )
	{
		// The elements, then two bytes for each stream, the first its stride, then how many elements are used.
		public int ElementCount => Declarations + MaxElements * ElementSize + Streams * 2;
		public int Size => Declarations + DeclarationCount * (MaxElements * ElementSize + Streams * 2 + 4) + Unread;
	}

	/// <summary>Where a LOD's header has its fields, from the end of its lists of sections on.</summary>
	protected readonly record struct LodLayout( int Chunk, int InlineOffset, int Name, int ShortName, int Bones );

	protected abstract SetLayout Set { get; }
	protected abstract SectionLayout Section { get; }
	protected virtual LodLayout Lod => new( Chunk: 20, InlineOffset: 36, Name: 56, ShortName: 64, Bones: 84 );
	protected virtual int MaxLods => 6;

	/// <summary>How many lists of sections a LOD has.</summary>
	protected abstract int SubsetCategoryCount { get; }
	protected abstract bool BonesThroughSectionList { get; }

	/// <summary>Reads the bones or parts the whole set shares, where the layout keeps them with it.</summary>
	protected virtual void ReadSetBones( ByteView file, MeshSet mesh ) { }

	/// <summary>Reads a LOD's own bones or parts, which are at the end of its header.</summary>
	protected abstract void ReadLodBones( ByteView file, long at, MeshSetLod lod );

	public MeshSet Read( byte[] data, byte[] resMeta )
	{
		var file = new ByteView( data );
		var mesh = new MeshSet
		{
			BoundsMin = Vector( file, 0 ),
			BoundsMax = Vector( file, VectorSize ),
			FullName = file.Text( file.I64( Set.FullName ) ),
			Name = file.Text( file.I64( Set.Name ) ),
			NameHash = file.U32( Set.NameHash ),
			Type = (MeshType)file.U32( Set.Type ),
		};
		ReadSetBones( file, mesh );

		int lods = Math.Min( (int)file.U16( Set.LodCount ), MaxLods );
		for ( int i = 0; i < lods; i++ )
		{
			var lod = ReadLod( file, file.I64( LodOffsets + i * 8 ) );
			if ( lod.PartTransforms.Length == 0 ) lod.PartTransforms = mesh.PartTransforms;
			mesh.Lods.Add( lod );
		}

		if ( resMeta is { Length: >= 8 } )
		{
			var meta = new ByteView( resMeta );
			if ( meta.U32( 0 ) != 0 && meta.U32( 4 ) != 0 ) TakeInlineBuffers( file, meta.U32( 0 ), mesh );
		}
		return mesh;
	}

	// Small LODs' vertices and indices are in the resource itself, one LOD's after another's, each starting on 16 bytes.
	static void TakeInlineBuffers( ByteView file, long at, MeshSet mesh )
	{
		foreach ( var lod in mesh.Lods.Where( l => l.ChunkId == Guid.Empty ) )
		{
			int size = (int)(lod.VertexBufferSize + lod.IndexBufferSize);
			if ( at + size > file.Length ) return;
			lod.InlineData = file.Bytes( at, size );
			at = (at + size + 15) & ~15L;
		}
	}

	MeshSetLod ReadLod( ByteView file, long at )
	{
		const int Categories = 20, CategorySize = 12;
		// What follows the lists of sections, from there.
		const int IndexFormat = 4, IndexSize = 8, VertexSize = 12;

		long buffers = at + Categories + SubsetCategoryCount * CategorySize;
		string TextFrom( long field ) => file.I64( field ) is not 0 and var text ? file.Text( text ) : null;

		var lod = new MeshSetLod
		{
			BonesThroughSectionList = BonesThroughSectionList,
			Type = (MeshType)file.U32( at ),
			Sections = file.Array( file.I64( at + 12 ), file.I32( at + 8 ), Section.Size, ReadSection ).ToList(),
			IndexBufferFormat = file.I32( buffers + IndexFormat ),
			IndexBufferSize = file.U32( buffers + IndexSize ),
			VertexBufferSize = file.U32( buffers + VertexSize ),
			ChunkId = file.Guid( buffers + Lod.Chunk ),
			InlineDataOffset = file.U32( buffers + Lod.InlineOffset ),
			Name = TextFrom( buffers + Lod.Name ),
			ShortName = TextFrom( buffers + Lod.ShortName ),
		};
		for ( int i = 0; i < SubsetCategoryCount; i++ )
		{
			long list = at + Categories + i * CategorySize;
			lod.SubsetCategories[i] = new List<byte>( file.Bytes( file.I64( list + 4 ), file.I32( list ) ) );
		}
		ReadLodBones( file, buffers + Lod.Bones, lod );
		return lod;
	}

	MeshSetSection ReadSection( ByteView file, long at )
	{
		long draw = at + Section.Draw;
		var section = new MeshSetSection
		{
			MaterialName = file.Text( file.I64( at + Section.Material ) ),
			MaterialId = file.I32( at + Section.MaterialId ),
			PrimitiveCount = file.U32( draw ),
			StartIndex = file.U32( draw + 4 ),
			VertexOffset = file.U32( draw + 8 ),
			VertexCount = file.U32( draw + 12 ),
			VertexStride = file.U8( draw + 16 ),
			PrimitiveType = file.U8( draw + 17 ),
			BonesPerVertex = file.U8( at + Section.BonesPerVertex ),
		};

		// Only the first declaration is used.
		long elements = at + Section.Declarations;
		section.Elements = file.Array( elements, Math.Min( (int)file.U8( at + Section.ElementCount ), MaxElements ), ElementSize, ( f, p ) => new VertexElement
		{
			Usage = f.U8( p ),
			Format = f.U8( p + 1 ),
			Offset = f.U8( p + 2 ),
			StreamIndex = f.U8( p + 3 ),
		} );
		section.StreamStrides = file.Array( elements + MaxElements * ElementSize, Section.Streams, 2, ( f, p ) => f.U8( p ) );

		int bones = Section.WideBoneCount ? file.U16( at + Section.BoneCount ) : file.U8( at + Section.BoneCount );
		if ( file.I64( at + Section.BoneList ) is not 0 and var list && bones > 0 )
			section.BoneList = file.Array( list, bones, 2, ( f, p ) => f.U16( p ) );
		return section;
	}

	protected static uint[] Words( ByteView file, long at, int count ) =>
		at == 0 ? System.Array.Empty<uint>() : file.Array( at, count, 4, ( f, p ) => f.U32( p ) );

	protected static BoneTransform[] Transforms( ByteView file, long at, int count ) =>
		at == 0 ? System.Array.Empty<BoneTransform>() : file.Array( at, count, TransformSize, ( f, p ) => new BoneTransform
		{
			Right = Vector( f, p ),
			Up = Vector( f, p + VectorSize ),
			Forward = Vector( f, p + VectorSize * 2 ),
			Translation = Vector( f, p + VectorSize * 3 ),
		} );

	// Three components, padded to four.
	static Vector3 Vector( ByteView file, long at ) => new( file.F32( at ), file.F32( at + 4 ), file.F32( at + 8 ) );
}
