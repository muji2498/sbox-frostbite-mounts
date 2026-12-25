using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Frostbite.IO;

namespace Frostbite.FileSystem;

/// <summary>
/// The game install, as the format code sees it.
/// </summary>
public interface IGameFileSource
{
	bool FileExists( string path );
	Stream OpenRead( string path );
}

public readonly record struct DataRef( Sha1 Sha1, Sha1 Delta = default, int File = -1, long Offset = 0, int Size = 0, int Bundle = -1 )
{
	public bool IsRaw => File >= 0;
	public bool IsPatched => !Delta.IsZero;
	public bool InPatchedBundle => Bundle >= 0 && !IsListed;
	/// <summary>Known only by its turn in a bundle stored whole, until it's placed.</summary>
	internal bool IsListed => Bundle >= 0 && Size < 0;
	public static DataRef Raw( int file, long offset, int size ) => new( default, default, file, offset, size );
	public static DataRef Patched( int bundle, long offset, int size ) => new( default, default, -1, offset, size, bundle );
	public static DataRef Listed( int bundle, int asset ) => new( default, default, -1, asset, -1, bundle );
}

public sealed class BundleEbxEntry
{
	public string Name;
	public DataRef Data;
	public uint OriginalSize;
}

public sealed class BundleResEntry
{
	public string Name;
	public DataRef Data;
	public uint OriginalSize;
	public uint ResType;
	public byte[] ResMeta;
	public ulong ResRid;
}

public sealed class BundleChunkEntry
{
	public Guid Id;
	public DataRef Data;
	public uint LogicalOffset;
	public uint LogicalSize;
	public long OriginalSize;
	// Where among its stored bytes the blocks holding its end, from LogicalOffset on, start and stop; 0 for neither where that isn't told.
	public int RangeStart, RangeEnd;
}

public sealed class BundleData
{
	public string Name;
	public List<BundleEbxEntry> Ebx { get; } = new();
	public List<BundleResEntry> Res { get; } = new();
	public List<BundleChunkEntry> Chunks { get; } = new();
}

/// <summary>
/// A Frostbite data layout.
/// </summary>
public interface IFrostbiteFileSystem : IDisposable
{
	void Initialize( Action<string> log );
	IEnumerable<BundleData> EnumerateBundles( Action<string> log );
	byte[] GetData( in DataRef data, int expectedSize = -1 );

	/// <summary>
	/// Data from some way into it on, without decoding what comes before; and how many of its stored bytes hold nothing
	/// asked for, with how much that is decoded, where it's in one place.
	/// </summary>
	byte[] GetDataFrom( in DataRef data, long from, out int storedBefore, out long decodedBefore );
	string Describe();

	/// <summary>Tells one state of the game's files from another without reading them through: what's kept of them is kept under it.</summary>
	string Version();

	/// <summary>The same data by where it is in the files, if it's in one place.</summary>
	DataRef Placed( in DataRef data );

	/// <summary>Finds beforehand what <see cref="Placed"/> would have to look through the files for, in the order it lies there.</summary>
	void Find( IEnumerable<DataRef> used );

	/// <summary>Writes what reading <paramref name="used"/> takes, for <see cref="Load"/> to stand in for <see cref="Initialize"/>.</summary>
	void Save( BinaryWriter to, IEnumerable<DataRef> used );
	void Load( BinaryReader from );
}

/// <summary>
/// Shared CAS plumbing: file streams, catalog lookup, block decoding.
/// </summary>
public abstract partial class CasFileSystemBase : IFrostbiteFileSystem
{
	protected readonly IGameFileSource Source;

	readonly List<string> _files = new();
	readonly Dictionary<string, int> _fileIndex = new( StringComparer.OrdinalIgnoreCase );
	readonly object _fileLock = new();
	// Open streams nobody is reading, by file: each read takes one, so reads don't wait for each other.
	readonly ConcurrentDictionary<int, ConcurrentBag<Stream>> _idle = new();

	// SHA1 to the compressed entry's location in a CAS archive.
	protected readonly Dictionary<Sha1, (int File, long Offset, int Size)> CasEntries = new();

	// SHA1 to (base, delta) for catalogs that store patches by SHA1.
	protected readonly Dictionary<Sha1, (Sha1 Base, Sha1 Delta)> CasPatches = new();

	protected CasFileSystemBase( IGameFileSource source ) => Source = source;

	public abstract void Initialize( Action<string> log );
	public abstract IEnumerable<BundleData> EnumerateBundles( Action<string> log );
	public virtual string Describe() => $"{CasEntries.Count} CAS resources";

	public int FileId( string path )
	{
		lock ( _fileLock )
		{
			if ( _fileIndex.TryGetValue( path, out int idx ) ) return idx;
			idx = _files.Count;
			_files.Add( path );
			_fileIndex[path] = idx;
			return idx;
		}
	}

	public string FilePath( int id )
	{
		lock ( _fileLock ) return _files[id];
	}

	public byte[] ReadRaw( int file, long offset, int size )
	{
		var buffer = new byte[size];
		var idle = _idle.GetOrAdd( file, _ => new() );
		if ( !idle.TryTake( out var stream ) ) stream = Source.OpenRead( FilePath( file ) );
		try
		{
			stream.Position = offset;
			int read = 0;
			while ( read < size )
			{
				int n = stream.Read( buffer, read, size - read );
				if ( n <= 0 ) break;
				read += n;
			}
		}
		finally { idle.Add( stream ); }
		return buffer;
	}

	public byte[] ReadRaw( string path, long offset, int size ) => ReadRaw( FileId( path ), offset, size );

	protected byte[] ReadAll( string path )
	{
		using var s = Source.OpenRead( path );
		var ms = new MemoryStream();
		s.CopyTo( ms );
		return ms.ToArray();
	}

	// Signed toc/cat files have a 0x22C byte header.
	protected static int SignedHeaderSize( byte[] data )
	{
		if ( data.Length < 4 ) return 0;
		uint magic = BitConverter.ToUInt32( data, 0 );
		return magic is 0x01CED100 or 0x03CED100 or 0x00CED100 ? 0x22C : 0;
	}

	protected DbObject ReadTocFile( string path )
	{
		if ( !Source.FileExists( path ) ) return null;
		var data = ReadAll( path );
		var r = new DataReader( data );
		r.Position = SignedHeaderSize( data );
		return DbObject.Read( r );
	}

	byte[] ReadCas( Sha1 sha1 )
	{
		if ( !CasEntries.TryGetValue( sha1, out var loc ) ) return null;
		return ReadRaw( loc.File, loc.Offset, loc.Size );
	}

	// Reads entries in disk order so the OS file cache holds them when they're read for real.
	public void Prefetch( IEnumerable<DataRef> refs, System.Threading.CancellationToken stop = default ) =>
		ReadInOrder( refs.SelectMany( d => d.InPatchedBundle ? PatchedBundles[d.Bundle].Places( d.Offset, d.Size ) : new[] { Placed( d ) } ).ToList(), ( _, _ ) => { }, stop );

	/// <summary>
	/// Puts things in the order their data lies on the disk. Of a patched bundle's the last comes first: the way to it goes past the others.
	/// </summary>
	public List<T> InOrder<T>( IEnumerable<T> all, Func<T, DataRef> dataOf ) =>
		all.Select( of => (Of: of, Data: Placed( dataOf( of ) )) ).Select( a => (a.Of, a.Data, At: a.Data.InPatchedBundle ? PatchedBundles[a.Data.Bundle].Start : a.Data) )
			.OrderBy( a => a.At.File ).ThenBy( a => a.At.Offset ).ThenByDescending( a => a.Data.Offset ).Select( a => a.Of ).ToList();

	/// <summary>
	/// Reads parts of files in the order they lie on the disk, as scattered reads cost far more on a hard drive, and gives out each
	/// by its index with a reader at its start. What was read may go on past its end.
	/// </summary>
	public void ReadInOrder( IReadOnlyList<DataRef> parts, Action<int, DataReader> each, System.Threading.CancellationToken stop = default )
	{
		var order = Enumerable.Range( 0, parts.Count ).Where( p => parts[p].IsRaw ).OrderBy( p => parts[p].File ).ThenBy( p => parts[p].Offset ).ToArray();

		const long Gap = 256 * 1024, MaxRead = 8 * 1024 * 1024;
		for ( int i = 0; i < order.Length && !stop.IsCancellationRequested; )
		{
			var first = parts[order[i]];
			long end = first.Offset + first.Size;
			int j = i + 1;
			// Merge neighbours: reading a small gap is cheaper than seeking over it.
			for ( ; j < order.Length && parts[order[j]] is var next && next.File == first.File && next.Offset - end <= Gap && next.Offset + next.Size - first.Offset <= MaxRead; j++ )
				end = Math.Max( end, next.Offset + next.Size );
			var read = ReadRaw( first.File, first.Offset, (int)(end - first.Offset) );
			for ( ; i < j; i++ )
			{
				int start = (int)(parts[order[i]].Offset - first.Offset);
				each( order[i], new DataReader( read, start, read.Length - start ) );
			}
		}
	}

	/// <summary>The first bytes of a part of a file, of which some have been read already.</summary>
	internal byte[] ReadStart( in DataRef part, DataReader read, int size )
	{
		size = Math.Clamp( size, 0, part.Size );
		return size <= read.Remaining ? read.Buffer.AsSpan( read.Position, size ).ToArray() : ReadRaw( part.File, part.Offset, size );
	}

	protected readonly List<PatchedBundle> PatchedBundles = new();
	protected readonly List<WholeBundle> WholeBundles = new();

	public byte[] GetData( in DataRef data, int expectedSize = -1 )
	{
		if ( data.InPatchedBundle )
			return PatchedBundles[data.Bundle].Read( data.Offset, data.Size );

		if ( data.IsRaw )
		{
			var raw = ReadRaw( data.File, data.Offset, data.Size );
			return CasBlocks.Decode( raw, 0, raw.Length, expectedSize );
		}

		if ( data.IsPatched )
			return Patched( data.Sha1, data.Delta );

		if ( CasPatches.TryGetValue( data.Sha1, out var patch ) )
			return Patched( patch.Base, patch.Delta );

		var bytes = ReadCas( data.Sha1 );
		return bytes is null ? null : CasBlocks.Decode( bytes, 0, bytes.Length, expectedSize );
	}

	public byte[] GetDataFrom( in DataRef data, long from, out int storedBefore, out long decodedBefore )
	{
		(storedBefore, decodedBefore) = (0, 0);
		if ( data.InPatchedBundle )
			return from < data.Size ? PatchedBundles[data.Bundle].Read( data.Offset + from, (int)(data.Size - from) ) : Array.Empty<byte>();
		if ( Placed( data ) is { IsRaw: true } placed )
		{
			var raw = ReadRaw( placed.File, placed.Offset, placed.Size );
			return CasBlocks.DecodeFrom( raw, from, out storedBefore, out decodedBefore );
		}
		return GetData( data ) is { } whole ? whole[(int)Math.Min( from, whole.Length )..] : null;
	}

	byte[] Patched( Sha1 baseSha1, Sha1 deltaSha1 )
	{
		var b = ReadCas( baseSha1 );
		var d = ReadCas( deltaSha1 );
		if ( b is null || d is null ) return null;
		return CasBlocks.DecodePatched( b, d );
	}

	public bool Contains( in DataRef data ) => data.IsRaw || data.InPatchedBundle || CasEntries.ContainsKey( data.Sha1 ) || CasPatches.ContainsKey( data.Sha1 );

	public void Dispose()
	{
		foreach ( var idle in _idle.Values )
			while ( idle.TryTake( out var stream ) ) stream.Dispose();
	}
}
