using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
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
	public bool InPatchedBundle => Bundle >= 0;
	public static DataRef Raw( int file, long offset, int size ) => new( default, default, file, offset, size );
	public static DataRef Patched( int bundle, long offset, int size ) => new( default, default, -1, offset, size, bundle );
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

	// Reads entries in disk order so the OS file cache holds them when they're read for real; scattered reads cost far more on a hard drive.
	public long Prefetch( IEnumerable<DataRef> refs )
	{
		var spans = new List<(int File, long Offset, int Size)>();
		foreach ( var data in refs )
		{
			if ( data.InPatchedBundle ) continue;
			if ( data.IsRaw ) { spans.Add( (data.File, data.Offset, data.Size) ); continue; }
			if ( !data.IsPatched && !CasPatches.ContainsKey( data.Sha1 ) && CasEntries.TryGetValue( data.Sha1, out var loc ) ) spans.Add( loc );
		}
		spans.Sort( ( a, b ) => a.File != b.File ? a.File.CompareTo( b.File ) : a.Offset.CompareTo( b.Offset ) );

		const long Gap = 256 * 1024, MaxRead = 8 * 1024 * 1024;
		long total = 0;
		for ( int i = 0; i < spans.Count; )
		{
			var (file, start, size) = spans[i];
			long end = start + size;
			int j = i + 1;
			// Merge neighbours: reading a small gap is cheaper than seeking over it.
			for ( ; j < spans.Count && spans[j].File == file && spans[j].Offset - end <= Gap && spans[j].Offset + spans[j].Size - start <= MaxRead; j++ )
				end = Math.Max( end, spans[j].Offset + spans[j].Size );
			ReadRaw( file, start, (int)(end - start) );
			total += end - start;
			i = j;
		}
		return total;
	}

	protected readonly List<PatchedBundle> PatchedBundles = new();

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
