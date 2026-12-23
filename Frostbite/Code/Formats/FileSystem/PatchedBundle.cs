using System;
using System.Collections.Generic;
using System.IO;
using Frostbite.IO;

namespace Frostbite.FileSystem;

/// <summary>
/// A non-CAS bundle stored as a delta against an older copy.
/// </summary>
public sealed class PatchedBundle
{
	readonly CasFileSystemBase _fs;
	readonly int _baseFile, _patchFile;
	readonly long _baseData, _deltaData;
	readonly int _baseLength, _deltaLength;
	readonly object _lock = new();
	List<Segment> _segments;
	readonly record struct Segment( long Out, int Length, int Base, int BaseLength, uint Op, int Delta, int DeltaLength );

	PatchedBundle( CasFileSystemBase fs, int baseFile, long baseData, int baseLength, int patchFile, long deltaData, int deltaLength )
	{
		_fs = fs;
		(_baseFile, _baseData, _baseLength) = (baseFile, baseData, baseLength);
		(_patchFile, _deltaData, _deltaLength) = (patchFile, deltaData, deltaLength);
	}

	// Reads a delta-patched bundle; baseFile -1 is a delta against nothing.
	public static BundleData Read( CasFileSystemBase fs, int index, int patchFile, long patchOffset, int patchSize,
		int baseFile, long baseOffset, int baseSize, out PatchedBundle patched )
	{
		patched = null;
		bool hasBase = baseFile >= 0;
		if ( patchSize < 20 || hasBase && baseSize < 4 ) return null;
		var head = fs.ReadRaw( patchFile, patchOffset, 16 );
		if ( BE( head, 0 ) != 1 ) return null;
		int headerSection = (int)BE( head, 8 ), dataSection = (int)BE( head, 12 );
		if ( 16L + headerSection + dataSection != patchSize ) return null;

		int baseHeader = hasBase ? (int)BE( fs.ReadRaw( baseFile, baseOffset, 4 ), 0 ) : 0;
		if ( hasBase && (baseHeader <= 0 || 4L + baseHeader > baseSize) ) return null;
		var edits = fs.ReadRaw( patchFile, patchOffset + 16, headerSection );
		var source = hasBase ? fs.ReadRaw( baseFile, baseOffset + 4, baseHeader ) : Array.Empty<byte>();

		var header = new MemoryStream( (int)BE( edits, 0 ) + 4 );
		header.Write( edits, 0, 4 );
		int p = 4, b = 0;
		while ( p + 4 <= edits.Length )
		{
			uint op = BE( edits, p );
			p += 4;
			int n = (int)(op & 0x3FFFFFFF);
			switch ( op >> 30 )
			{
				case 0: header.Write( source, b, n ); b += n; break;
				case 1: b += n; break;
				case 2: header.Write( edits, p, n ); p += n; break;
				default: throw new InvalidDataException( $"unknown bundle header edit {op:X8}" );
			}
		}
		if ( header.Length - 4 != BE( edits, 0 ) ) throw new InvalidDataException( "patched bundle header has the wrong size" );

		var bundle = BinaryBundle.Read( header.ToArray() );
		long offset = 0;
		foreach ( var e in bundle.Ebx ) { e.Data = DataRef.Patched( index, offset, (int)e.OriginalSize ); offset += e.OriginalSize; }
		foreach ( var e in bundle.Res ) { e.Data = DataRef.Patched( index, offset, (int)e.OriginalSize ); offset += e.OriginalSize; }
		foreach ( var c in bundle.Chunks ) { c.Data = DataRef.Patched( index, offset, (int)c.OriginalSize ); offset += c.OriginalSize; }

		patched = new PatchedBundle( fs, baseFile, baseOffset + 4 + baseHeader, hasBase ? baseSize - 4 - baseHeader : 0,
			patchFile, patchOffset + 16 + headerSection, dataSection );
		return bundle;
	}

	public byte[] Read( long offset, int size )
	{
		var segments = Segments();
		var result = new byte[size];
		int i = FindSegment( segments, offset );
		long end = offset + size;
		for ( ; i < segments.Count && segments[i].Out < end; i++ )
		{
			var s = segments[i];
			var bytes = Decode( s );
			long from = Math.Max( offset, s.Out ), to = Math.Min( end, s.Out + Math.Min( s.Length, bytes.Length ) );
			if ( to > from ) Buffer.BlockCopy( bytes, (int)(from - s.Out), result, (int)(from - offset), (int)(to - from) );
		}
		return result;
	}

	static int FindSegment( List<Segment> segments, long offset )
	{
		int lo = 0, hi = segments.Count - 1;
		while ( lo < hi )
		{
			int mid = (lo + hi + 1) / 2;
			if ( segments[mid].Out <= offset ) lo = mid; else hi = mid - 1;
		}
		return lo;
	}

	byte[] Decode( Segment s )
	{
		var baseBytes = s.BaseLength > 0 ? _fs.ReadRaw( _baseFile, _baseData + s.Base, s.BaseLength ) : Array.Empty<byte>();
		var delta = new byte[4 + s.DeltaLength];
		delta[0] = (byte)(s.Op >> 24); delta[1] = (byte)(s.Op >> 16); delta[2] = (byte)(s.Op >> 8); delta[3] = (byte)s.Op;
		if ( s.DeltaLength > 0 ) Buffer.BlockCopy( _fs.ReadRaw( _patchFile, _deltaData + s.Delta, s.DeltaLength ), 0, delta, 4, s.DeltaLength );
		return CasBlocks.DecodePatched( baseBytes, delta );
	}

	List<Segment> Segments()
	{
		lock ( _lock ) return _segments ??= Scan();
	}

	// Walks the delta stream (ops as in CasBlocks.DecodePatched), sizing each op's output from block headers.
	List<Segment> Scan()
	{
		var segments = new List<Segment>();
		var d = new DataReader( _fs.ReadRaw( _patchFile, _deltaData, _deltaLength ) );
		long output = 0;
		int basePos = 0;

		// Each base block's 8 byte header; reading only those touches a fraction of the base's data.
		(int Decompressed, int Stored) BaseBlock()
		{
			int n = Math.Min( 40, _baseLength - basePos );
			if ( n <= 0 ) throw new InvalidDataException( "delta reads past its base" );
			return CasBlocks.BlockSize( new DataReader( _fs.ReadRaw( _baseFile, _baseData + basePos, n ) ) );
		}

		void Add( int length, int baseStart, int baseLength, uint op, int delta, int deltaLength )
		{
			segments.Add( new Segment( output, length, baseStart, baseLength, op, delta, deltaLength ) );
			output += length;
		}

		while ( !d.Eof )
		{
			uint op = d.ReadUInt32BE();
			int type = (int)(op >> 28), count = (int)(op & 0x0FFFFFFF);
			int start = d.Position;
			switch ( type )
			{
				case 0: // base blocks as they are
					for ( int i = 0; i < count; i++ )
					{
						var block = BaseBlock();
						Add( block.Decompressed, basePos, block.Stored, 0x00000001, 0, 0 );
						basePos += block.Stored;
					}
					break;

				case 1: // a base block with delta blocks spliced in
					{
						var block = BaseBlock();
						int length = block.Decompressed;
						for ( int i = 0; i < count; i++ )
						{
							d.ReadUInt16BE(); // where
							length -= d.ReadUInt16BE(); // base bytes replaced
							var spliced = CasBlocks.BlockSize( d );
							length += spliced.Decompressed;
							d.Position += spliced.Stored;
						}
						Add( length, basePos, block.Stored, op, start, d.Position - start );
						basePos += block.Stored;
						break;
					}

				case 2: // a base block edited byte by byte
					{
						var block = BaseBlock();
						int length = d.ReadUInt16BE() + 1;
						d.Position += count;
						Add( length, basePos, block.Stored, op, start, d.Position - start );
						basePos += block.Stored;
						break;
					}

				case 3: // new blocks
					for ( int i = 0; i < count; i++ )
					{
						var block = CasBlocks.BlockSize( d );
						Add( block.Decompressed, -1, 0, 0x30000001, d.Position, block.Stored );
						d.Position += block.Stored;
					}
					break;

				case 4: // base blocks dropped
					for ( int i = 0; i < count; i++ ) basePos += BaseBlock().Stored;
					break;

				default:
					throw new InvalidDataException( $"unknown delta op {op:X8}" );
			}
		}

		// Base blocks after the last op carry over.
		while ( basePos < _baseLength )
		{
			var block = BaseBlock();
			Add( block.Decompressed, basePos, block.Stored, 0x00000001, 0, 0 );
			basePos += block.Stored;
		}
		return segments;
	}

	static uint BE( byte[] b, int o ) => (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]);
}
