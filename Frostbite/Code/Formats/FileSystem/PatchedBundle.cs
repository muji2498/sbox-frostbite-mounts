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
	readonly int _index;
	readonly int _baseFile, _patchFile;
	readonly long _baseData, _deltaData;
	readonly int _baseLength, _deltaLength;
	readonly FileStretch _base, _delta;
	readonly object _lock = new();
	readonly record struct Segment( long Out, int Length, int Base, int BaseLength, uint Op, int Delta, int DeltaLength )
	{
		public long End => Out + Length;
	}

	// Its segments as far as it's been walked, and the walk to go on with; how many of them the cache has.
	List<Segment> _segments;
	IEnumerator<Segment> _walk;
	int _saved;

	PatchedBundle( CasFileSystemBase fs, int index, int baseFile, long baseData, int baseLength, int patchFile, long deltaData, int deltaLength )
	{
		(_fs, _index) = (fs, index);
		(_baseFile, _baseData, _baseLength) = (baseFile, baseData, baseLength);
		(_patchFile, _deltaData, _deltaLength) = (patchFile, deltaData, deltaLength);
		(_base, _delta) = (new FileStretch( fs, baseFile, baseData, baseLength ), new FileStretch( fs, patchFile, deltaData, deltaLength ));
	}

	// A delta starts with four words, the last two the sizes of its edits to the bundle's header and of those to its data.
	const int DeltaHead = 16;

	/// <summary>How long the header is of a delta that a reader is at, edits and all.</summary>
	public static int HeaderSize( DataReader r ) => r.Remaining < DeltaHead ? 0 : DeltaHead + (int)BE( r.Buffer, r.Position + 8 );

	/// <summary>
	/// Reads a delta-patched bundle from the header of its delta and that of the bundle it's against, which is nowhere for a
	/// delta against nothing.
	/// </summary>
	public static BundleData Read( CasFileSystemBase fs, int index, in DataRef delta, byte[] edits, in DataRef original, byte[] source, out PatchedBundle patched )
	{
		patched = null;
		if ( edits is null || edits.Length < DeltaHead + 4 || BE( edits, 0 ) != 1 ) return null;
		int headerSection = (int)BE( edits, 8 ), dataSection = (int)BE( edits, 12 );
		if ( (long)DeltaHead + headerSection + dataSection != delta.Size ) return null;

		bool hasBase = original.IsRaw;
		if ( hasBase && (source is not { Length: > 4 } || source.Length != 4L + BE( source, 0 )) ) return null;
		source ??= new byte[4];

		var header = new MemoryStream( (int)BE( edits, DeltaHead ) + 4 );
		header.Write( edits, DeltaHead, 4 );
		int p = DeltaHead + 4, b = 4;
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
		if ( header.Length - 4 != BE( edits, DeltaHead ) ) throw new InvalidDataException( "patched bundle header has the wrong size" );

		var bundle = BinaryBundle.Read( header.ToArray() );
		long offset = 0;
		foreach ( var e in bundle.Ebx ) { e.Data = DataRef.Patched( index, offset, (int)e.OriginalSize ); offset += e.OriginalSize; }
		foreach ( var e in bundle.Res ) { e.Data = DataRef.Patched( index, offset, (int)e.OriginalSize ); offset += e.OriginalSize; }
		foreach ( var c in bundle.Chunks ) { c.Data = DataRef.Patched( index, offset, (int)c.OriginalSize ); offset += c.OriginalSize; }

		patched = new PatchedBundle( fs, index, original.File, original.Offset + source.Length, hasBase ? original.Size - source.Length : 0,
			delta.File, delta.Offset + edits.Length, dataSection );
		return bundle;
	}

	public byte[] Read( long offset, int size )
	{
		var result = new byte[size];
		long end = offset + size;
		foreach ( var s in Segments( offset, end ) )
		{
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

	/// <summary>Where its data starts: in the bundle the delta is against, if there is one.</summary>
	internal DataRef Start => _baseLength > 0 ? DataRef.Raw( _baseFile, _baseData, 0 ) : DataRef.Raw( _patchFile, _deltaData, 0 );

	/// <summary>
	/// Where what a part of it is made from lies. Past what's been walked, that's all from there on that it can reach to at
	/// most, or nothing where the part is a long way on.
	/// </summary>
	internal IEnumerable<DataRef> Places( long offset, int size )
	{
		const long LongWay = 1024 * 1024;
		lock ( _lock )
		{
			if ( _segments is null ) LoadWalk();
			long walked = _segments.Count == 0 ? 0 : _segments[^1].End, end = offset + size;
			var places = new List<DataRef>();
			if ( end <= walked )
			{
				for ( int i = FindSegment( _segments, offset ); i < _segments.Count && _segments[i].Out < end; i++ )
				{
					var s = _segments[i];
					if ( s.BaseLength > 0 ) places.Add( DataRef.Raw( _baseFile, _baseData + s.Base, s.BaseLength ) );
					if ( s.DeltaLength > 0 ) places.Add( DataRef.Raw( _patchFile, _deltaData + s.Delta, s.DeltaLength ) );
				}
			}
			else if ( end - walked <= LongWay )
			{
				DataRef On( int file, long data, int from, int length ) => DataRef.Raw( file, data + from, (int)Math.Min( Math.Max( end - walked, FileStretch.FirstPiece ), length - from ) );
				int inBase = 0, inDelta = 0;
				foreach ( var s in _segments ) (inBase, inDelta) = (Math.Max( inBase, s.Base + s.BaseLength ), Math.Max( inDelta, s.Delta + s.DeltaLength ));
				if ( inBase < _baseLength ) places.Add( On( _baseFile, _baseData, inBase, _baseLength ) );
				if ( inDelta < _deltaLength ) places.Add( On( _patchFile, _deltaData, inDelta, _deltaLength ) );
			}
			return places;
		}
	}

	// The segments a stretch of the output comes from.
	Segment[] Segments( long from, long to )
	{
		lock ( _lock )
		{
			if ( _segments is null ) LoadWalk();
			while ( (_segments.Count == 0 || _segments[^1].End < to) && WalkOn() ) { }
			_base.Release();
			_delta.Release();
			int first = _segments.Count == 0 ? 0 : FindSegment( _segments, from ), last = first;
			while ( last < _segments.Count && _segments[last].Out < to ) last++;
			return _segments.GetRange( first, last - first ).ToArray();
		}
	}

	bool WalkOn()
	{
		// Picked up from the cache, it goes over what's known again first.
		if ( _walk is null )
		{
			_walk = Walk().GetEnumerator();
			for ( int i = 0; i < _segments.Count; i++ ) _walk.MoveNext();
		}
		if ( !_walk.MoveNext() ) return false;
		_segments.Add( _walk.Current );
		return true;
	}

	string WalkKey => $"frostbite-bundle-walk-{_index}";

	void LoadWalk()
	{
		_segments = new();
		try
		{
			if ( _fs.LoadCache?.Invoke( WalkKey ) is not { Length: > 0 } data ) return;
			var r = new DataReader( data );
			long output = 0;
			while ( !r.Eof )
			{
				var segment = new Segment( output, r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadUInt32(), r.ReadInt32(), r.ReadInt32() );
				_segments.Add( segment );
				output = segment.End;
			}
			_saved = _segments.Count;
		}
		catch { _segments.Clear(); }
	}

	internal void SaveWalk()
	{
		lock ( _lock )
		{
			if ( _segments is null || _segments.Count == _saved ) return;
			var data = new MemoryStream();
			var w = new BinaryWriter( data );
			foreach ( var s in _segments ) { w.Write( s.Length ); w.Write( s.Base ); w.Write( s.BaseLength ); w.Write( s.Op ); w.Write( s.Delta ); w.Write( s.DeltaLength ); }
			_fs.SaveCache( WalkKey, data.ToArray() );
			_saved = _segments.Count;
		}
	}

	internal void Save( BinaryWriter to )
	{
		to.Write( _baseFile ); to.Write( _baseData ); to.Write( _baseLength );
		to.Write( _patchFile ); to.Write( _deltaData ); to.Write( _deltaLength );
	}

	internal static PatchedBundle Load( CasFileSystemBase fs, int index, BinaryReader from ) =>
		new( fs, index, from.ReadInt32(), from.ReadInt64(), from.ReadInt32(), from.ReadInt32(), from.ReadInt64(), from.ReadInt32() );

	// Walks the delta stream (ops as in CasBlocks.DecodePatched), sizing each op's output from block headers. The ebx come
	// first in a bundle and the chunks last, so what's asked for early on takes only the start of it.
	IEnumerable<Segment> Walk()
	{
		long output = 0;
		int basePos = 0, deltaPos = 0;

		(int Decompressed, int Stored) BaseBlock()
		{
			if ( basePos >= _baseLength ) throw new InvalidDataException( "delta reads past its base" );
			return CasBlocks.BlockSize( _base.At( basePos, CasBlocks.LongestHeader ) );
		}

		Segment Next( int length, int baseStart, int baseLength, uint op, int delta, int deltaLength )
		{
			var segment = new Segment( output, length, baseStart, baseLength, op, delta, deltaLength );
			output += length;
			return segment;
		}

		while ( deltaPos < _deltaLength )
		{
			uint op = _delta.At( deltaPos, 4 ).ReadUInt32BE();
			int type = (int)(op >> 28), count = (int)(op & 0x0FFFFFFF);
			int start = deltaPos += 4;
			switch ( type )
			{
				case 0: // base blocks as they are
					for ( int i = 0; i < count; i++ )
					{
						var block = BaseBlock();
						yield return Next( block.Decompressed, basePos, block.Stored, 0x00000001, 0, 0 );
						basePos += block.Stored;
					}
					break;

				case 1: // a base block with delta blocks spliced in
					{
						var block = BaseBlock();
						int length = block.Decompressed;
						for ( int i = 0; i < count; i++ )
						{
							var d = _delta.At( deltaPos, 4 + CasBlocks.LongestHeader );
							d.ReadUInt16BE(); // where
							length -= d.ReadUInt16BE(); // base bytes replaced
							var spliced = CasBlocks.BlockSize( d );
							length += spliced.Decompressed;
							deltaPos += 4 + spliced.Stored;
						}
						yield return Next( length, basePos, block.Stored, op, start, deltaPos - start );
						basePos += block.Stored;
						break;
					}

				case 2: // a base block edited byte by byte
					{
						var block = BaseBlock();
						int length = _delta.At( deltaPos, 2 ).ReadUInt16BE() + 1;
						deltaPos += 2 + count;
						yield return Next( length, basePos, block.Stored, op, start, deltaPos - start );
						basePos += block.Stored;
						break;
					}

				case 3: // new blocks
					for ( int i = 0; i < count; i++ )
					{
						var block = CasBlocks.BlockSize( _delta.At( deltaPos, CasBlocks.LongestHeader ) );
						yield return Next( block.Decompressed, -1, 0, 0x30000001, deltaPos, block.Stored );
						deltaPos += block.Stored;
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
			yield return Next( block.Decompressed, basePos, block.Stored, 0x00000001, 0, 0 );
			basePos += block.Stored;
		}
	}

	static uint BE( byte[] b, int o ) => (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]);
}
