using System;
using Frostbite.IO;

namespace Frostbite.FileSystem;

/// <summary>
/// A binary superbundle or bundle.
/// </summary>
/// <remarks>
/// Big endian: the header's size, then a header of 8 words (magic; assets in all; ebx, resources and chunks among them; where
/// the names and the chunks' meta start, counted from the magic; the meta's size) and its tables, one after another:
/// a hash for each asset, unless the magic says there are none; name and size for each ebx, then each resource; the resources'
/// types, then their 16 bytes of meta, then their ids; and each chunk's id, logical offset and logical size.
/// </remarks>
public static class BinaryBundle
{
	const uint NoHashes = 0xB3EDF05D, Encrypted = 0xB380B6AD;

	const int SizeField = 4, Tables = SizeField + 8 * 4;
	const int HashSize = 20, NameEntry = 8, MetaSize = 16, ChunkEntry = 24;

	public static BundleData Read( byte[] data )
	{
		var view = new ByteView( data );
		int Word( int index ) => (int)view.BigU32( SizeField + index * 4 );

		uint magic = (uint)Word( 0 );
		if ( magic == Encrypted ) throw new NotSupportedException( "Encrypted binary bundle" );

		int ebx = Word( 2 ), res = Word( 3 ), chunks = Word( 4 );
		int names = SizeField + Word( 5 );
		bool hashed = magic != NoHashes;

		int entries = Tables + (hashed ? Word( 1 ) * HashSize : 0);
		int types = entries + (ebx + res) * NameEntry;
		int metas = types + res * 4;
		int ids = metas + res * MetaSize;
		int chunkEntries = ids + res * 8;

		DataRef DataOf( int asset ) => new( hashed ? view.Sha1( Tables + asset * HashSize ) : default );
		string NameOf( int asset ) => view.Text( names + view.BigU32( entries + asset * NameEntry ) );
		uint SizeOf( int asset ) => view.BigU32( entries + asset * NameEntry + 4 );

		var bundle = new BundleData();
		for ( int i = 0; i < ebx; i++ )
			bundle.Ebx.Add( new BundleEbxEntry { Name = NameOf( i ), OriginalSize = SizeOf( i ), Data = DataOf( i ) } );

		for ( int i = 0; i < res; i++ )
			bundle.Res.Add( new BundleResEntry
			{
				Name = NameOf( ebx + i ),
				OriginalSize = SizeOf( ebx + i ),
				Data = DataOf( ebx + i ),
				ResType = view.BigU32( types + i * 4 ),
				ResMeta = view.Bytes( metas + i * MetaSize, MetaSize ),
				ResRid = view.BigU64( ids + i * 8 ),
			} );

		for ( int i = 0; i < chunks; i++ )
		{
			int at = chunkEntries + i * ChunkEntry;
			uint offset = view.BigU32( at + 16 ), size = view.BigU32( at + 20 );
			bundle.Chunks.Add( new BundleChunkEntry
			{
				Id = view.BigGuid( at ),
				Data = DataOf( ebx + res + i ),
				LogicalOffset = offset,
				LogicalSize = size,
				// What's stored of a part of a chunk starts at the 64 KB before it.
				OriginalSize = (offset & 0xFFFF) | size,
			} );
		}
		return bundle;
	}

	/// <summary>Reads a bundle whose assets' blocks follow its header in the same file, in the order it lists them.</summary>
	public static BundleData ReadWithData( byte[] data, int fileId, long fileOffset )
	{
		var bundle = Read( data );
		var blocks = new DataReader( data );
		blocks.Position = SizeField + blocks.ReadInt32BE();

		// An asset is as many blocks as hold its size.
		DataRef Take( long size )
		{
			int start = blocks.Position;
			while ( size > 0 && blocks.Remaining >= 8 )
			{
				var block = CasBlocks.BlockSize( blocks );
				blocks.Position += block.Stored;
				size -= block.Decompressed;
			}
			return DataRef.Raw( fileId, fileOffset + start, blocks.Position - start );
		}

		foreach ( var e in bundle.Ebx ) e.Data = Take( e.OriginalSize );
		foreach ( var e in bundle.Res ) e.Data = Take( e.OriginalSize );
		foreach ( var c in bundle.Chunks ) c.Data = Take( c.OriginalSize );
		return bundle;
	}
}
