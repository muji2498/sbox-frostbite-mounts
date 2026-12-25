using System;
using System.Collections.Generic;
using System.IO;
using Frostbite.Compression;

namespace Frostbite.IO;

/// <summary>
/// Decodes the block streams assets are stored as.
/// </summary>
/// <remarks>
/// A block is an 8 byte big endian word and its stored bytes. From the top, the word is 8 bits unused here, 24 of decoded
/// size, 8 of codec (the highest unused), 4 unused and 20 of stored size. An uncompressed block's
/// stored size is its decoded one, whatever the word says.
/// </remarks>
public static class CasBlocks
{
	const int Stored = 0x00, Lz4 = 0x09, Zstandard = 0x0F;

	// What can stand before an entry's first block, starting with a tag.
	const uint EntryTag = 0xFACE0FF0;
	const int EntryHeaderSize = 32;
	public const int BlockHeaderSize = 8;
	/// <summary>The most bytes a block's size is told from.</summary>
	public const int LongestHeader = EntryHeaderSize + BlockHeaderSize;

	[ThreadStatic] static ZstdDecoder _zstd;

	readonly record struct Block( int Codec, int Data, int StoredSize, int DecodedSize )
	{
		public int End => Data + StoredSize;
	}

	static Block BlockAt( DataReader r )
	{
		var view = new ByteView( r.Buffer );
		int at = r.Position;
		if ( r.Remaining >= EntryHeaderSize && view.BigU32( at ) == EntryTag ) at += EntryHeaderSize;

		ulong word = view.BigU64( at );
		int decoded = (int)(word >> 32) & 0xFFFFFF;
		int codec = (int)(word >> 24) & 0x7F;
		int stored = codec == Stored ? decoded : (int)word & 0xFFFFF;
		return new Block( codec, at + BlockHeaderSize, stored, decoded );
	}

	static Block NextBlock( DataReader r )
	{
		var block = BlockAt( r );
		r.Position = block.End;
		return block;
	}

	static void Decode( byte[] source, Block block, byte[] target, int at )
	{
		switch ( block.Codec )
		{
			case Stored: Buffer.BlockCopy( source, block.Data, target, at, block.DecodedSize ); break;
			case Lz4: Lz4Decoder.Decompress( source, block.Data, block.StoredSize, target, at, block.DecodedSize ); break;
			case Zstandard: (_zstd ??= new ZstdDecoder()).Decompress( source, block.Data, block.StoredSize, target, at ); break;
			default: throw new NotSupportedException( $"Unsupported Frostbite compression type 0x{block.Codec:X2}" );
		}
	}

	static byte[] DecodeNext( DataReader r )
	{
		var block = NextBlock( r );
		var decoded = new byte[block.DecodedSize];
		Decode( r.Buffer, block, decoded, 0 );
		return decoded;
	}

	/// <summary>Decodes a stream; with <paramref name="expectedSize"/>, only as many blocks as fill it.</summary>
	public static byte[] Decode( byte[] src, int offset, int length, int expectedSize = -1 )
	{
		var r = new DataReader( src, offset, length );
		var blocks = new List<Block>();
		int size = 0;
		while ( !r.Eof && (expectedSize < 0 || size < expectedSize) )
		{
			var block = NextBlock( r );
			blocks.Add( block );
			size += block.DecodedSize;
		}

		var decoded = new byte[expectedSize < 0 ? size : expectedSize];
		int at = 0;
		foreach ( var block in blocks )
		{
			Decode( src, block, decoded, at );
			at += block.DecodedSize;
		}
		return decoded;
	}

	/// <summary>Decodes a stream from some way into what it holds on, passing over the blocks before that: how long they are is told too.</summary>
	public static byte[] DecodeFrom( byte[] src, long from, out int storedBefore, out long decodedBefore )
	{
		var r = new DataReader( src );
		var blocks = new List<Block>();
		(storedBefore, decodedBefore) = (0, 0);
		int size = 0;
		while ( !r.Eof )
		{
			var block = NextBlock( r );
			if ( blocks.Count == 0 && decodedBefore + block.DecodedSize <= from ) { decodedBefore += block.DecodedSize; storedBefore = r.Offset; continue; }
			blocks.Add( block );
			size += block.DecodedSize;
		}

		int skipped = (int)Math.Min( from - decodedBefore, size );
		var decoded = new byte[size - skipped];
		int at = -skipped;
		foreach ( var block in blocks )
		{
			if ( at >= 0 ) Decode( src, block, decoded, at );
			else
			{
				var whole = new byte[block.DecodedSize];
				Decode( src, block, whole, 0 );
				Buffer.BlockCopy( whole, -at, decoded, 0, Math.Max( 0, whole.Length + at ) );
			}
			at += block.DecodedSize;
		}
		return decoded;
	}

	/// <summary>The size of the next block decoded, and with its headers as it's stored. The reader stays where it is.</summary>
	public static (int Decompressed, int Stored) BlockSize( DataReader r )
	{
		var block = BlockAt( r );
		return (block.DecodedSize, block.End - r.Position);
	}

	// What a delta does, in the top 4 bits of each of its instructions; the rest is a count.
	enum DeltaOp { KeepBlocks, SpliceBlocks, EditBytes, AddBlocks, DropBlocks }

	/// <summary>
	/// Rebuilds a patched entry from the block stream it's based on and its delta, a list of big endian instructions that go
	/// through the base's blocks in order. Blocks the delta doesn't reach are kept.
	/// </summary>
	public static byte[] DecodePatched( byte[] baseData, byte[] deltaData )
	{
		var result = new MemoryStream();
		var original = new DataReader( baseData );
		var delta = new DataReader( deltaData );

		while ( !delta.Eof )
		{
			uint instruction = delta.ReadUInt32BE();
			int count = (int)(instruction & 0x0FFFFFFF);
			switch ( (DeltaOp)(instruction >> 28) )
			{
				case DeltaOp.KeepBlocks: CopyBlocks( original, count, result ); break;
				case DeltaOp.AddBlocks: CopyBlocks( delta, count, result ); break;
				case DeltaOp.DropBlocks: for ( int i = 0; i < count; i++ ) NextBlock( original ); break;
				case DeltaOp.SpliceBlocks: Edit( DecodeNext( original ), Splices( delta, count ), result ); break;
				case DeltaOp.EditBytes:
					// The edited block's size less one comes first, and isn't part of the count of bytes.
					long end = result.Length + delta.ReadUInt16BE() + 1;
					Edit( DecodeNext( original ), ByteEdits( delta, count ), result );
					result.SetLength( end );
					result.Position = end;
					break;
				default: throw new InvalidDataException( $"Unknown delta instruction {instruction:X8}" );
			}
		}

		CopyBlocks( original, int.MaxValue, result );
		return result.ToArray();
	}

	static void CopyBlocks( DataReader from, int count, MemoryStream result )
	{
		for ( int i = 0; i < count && !from.Eof; i++ ) result.Write( DecodeNext( from ) );
	}

	// At a place in the original block, bytes left out and others put in.
	readonly record struct Replacement( int At, int Removed, ReadOnlyMemory<byte> Added );

	static void Edit( byte[] block, IEnumerable<Replacement> edits, MemoryStream result )
	{
		int kept = 0;
		foreach ( var edit in edits )
		{
			result.Write( block.AsSpan( kept, edit.At - kept ) );
			result.Write( edit.Added.Span );
			kept = edit.At + edit.Removed;
		}
		if ( kept < block.Length ) result.Write( block.AsSpan( kept ) );
	}

	static IEnumerable<Replacement> Splices( DataReader delta, int count )
	{
		for ( int i = 0; i < count; i++ )
		{
			int at = delta.ReadUInt16BE(), removed = delta.ReadUInt16BE();
			yield return new Replacement( at, removed, DecodeNext( delta ) );
		}
	}

	static IEnumerable<Replacement> ByteEdits( DataReader delta, int bytes )
	{
		int end = delta.Position + bytes;
		while ( delta.Position < end )
		{
			int at = delta.ReadUInt16BE(), removed = delta.ReadByte(), added = delta.ReadByte();
			yield return new Replacement( at, removed, delta.Buffer.AsMemory( delta.Position, added ) );
			delta.Position += added;
		}
	}
}
