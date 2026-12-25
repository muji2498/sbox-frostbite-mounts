using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;
using Frostbite.FileSystem;
using Frostbite.IO;

namespace Frostbite;

public sealed class EbxAssetInfo
{
	public string Name;
	public DataRef Data;
	public uint OriginalSize;
	public int BundleIndex;
}

public sealed class ResAssetInfo
{
	public string Name;
	public DataRef Data;
	public uint OriginalSize;
	public uint ResType;
	public byte[] ResMeta;
	public ulong ResRid;
}

public sealed class ChunkAssetInfo
{
	public Guid Id;
	public DataRef Data;
	public uint LogicalOffset;
	public uint LogicalSize;
	// Null where it isn't known.
	public ChunkEnd End;
}

/// <summary>The end of a chunk, a texture's smaller mips say, as data of its own, and where in the whole chunk it starts.</summary>
public sealed record ChunkEnd( DataRef Data, uint Offset );

/// <summary>
/// Index of every EBX, RES and chunk across all bundles in the game.
/// </summary>
public sealed partial class AssetDatabase : IDisposable
{
	public IFrostbiteFileSystem FileSystem { get; }
	public FrostbiteFormats Formats { get; }

	public GameConventions Conventions { get; init; } = GameConventions.Default;

	public Dictionary<string, EbxAssetInfo> Ebx { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, ResAssetInfo> Res { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<ulong, ResAssetInfo> ResByRid { get; } = new();
	public Dictionary<Guid, ChunkAssetInfo> Chunks { get; } = new();
	public List<string> Bundles { get; } = new();

	public Action<string> Log { get; set; }

	public AssetDatabase( IGameFileSource source, FrostbiteFormats formats )
	{
		Formats = formats;
		FileSystem = formats.FileSystem( source );
	}

	public Resources.MeshSet ReadMeshSet( ResAssetInfo res ) => Formats.Mesh.Read( GetResData( res ), res.ResMeta );

	public Resources.TextureResource ReadTexture( ResAssetInfo res ) => Formats.Texture.Read( GetResData( res ) );
	public bool IsTexture( ResAssetInfo res ) => res.ResType == Formats.Texture.ResType;

	public Resources.DecodedSection DecodeSection( byte[] buffer, Resources.MeshSetLod lod, Resources.MeshSetSection section ) =>
		TakeSectionAhead( lod, section ) ?? Resources.MeshDecoder.Decode( buffer, lod, section, lod.BonesThroughSectionList );

	public byte[] GetLodBuffer( Resources.MeshSetLod lod ) => lod.ChunkId != Guid.Empty ? GetChunkData( lod.ChunkId ) : lod.InlineData;

	public void Initialize()
	{
		var watch = System.Diagnostics.Stopwatch.StartNew();
		if ( FileSystem is CasFileSystemBase cas )
		{
			cas.LoadCache = key => LoadCache?.Invoke( CacheKey( key ) );
			cas.SaveCache = ( key, bytes ) => SaveCache?.Invoke( CacheKey( key ), bytes );
		}
		if ( LoadIndex() ) return;
		FileSystem.Initialize( Log );
		Log?.Invoke( $"{FileSystem.Describe()} in {watch.ElapsedMilliseconds} ms" );
		watch.Restart();

		foreach ( var bundle in FileSystem.EnumerateBundles( Log ) )
		{
			int bundleIndex = Bundles.Count;
			Bundles.Add( bundle.Name );

			// The first bundle to list an asset wins.
			foreach ( var e in bundle.Ebx )
			{
				if ( string.IsNullOrEmpty( e.Name ) ) continue;
				var name = e.Name.ToLowerInvariant();
				if ( Ebx.ContainsKey( name ) ) continue;
				Ebx[name] = new EbxAssetInfo { Name = name, Data = e.Data, OriginalSize = e.OriginalSize, BundleIndex = bundleIndex };
			}

			foreach ( var e in bundle.Res )
			{
				if ( string.IsNullOrEmpty( e.Name ) ) continue;
				var name = e.Name.ToLowerInvariant();
				if ( Res.ContainsKey( name ) ) continue;
				var info = new ResAssetInfo { Name = name, Data = e.Data, OriginalSize = e.OriginalSize, ResType = e.ResType, ResMeta = e.ResMeta, ResRid = e.ResRid };
				Res[name] = info;
				if ( e.ResRid != 0 ) ResByRid.TryAdd( e.ResRid, info );
			}

			// A bundle can carry just the end of a chunk while a whole copy is in a chunks superbundle: the whole copy wins.
			foreach ( var c in bundle.Chunks )
			{
				if ( Chunks.TryGetValue( c.Id, out var chunk ) && (chunk.LogicalOffset == 0 || c.LogicalOffset != 0) ) NoteEnd( chunk, c );
				else NoteEnd( Chunks[c.Id] = new ChunkAssetInfo { Id = c.Id, Data = c.Data, LogicalOffset = c.LogicalOffset, LogicalSize = c.LogicalSize }, c );
			}
		}

		// Hashes tell the game's data apart; from here on it's by its place, which takes no looking up.
		Fingerprint();
		foreach ( var e in Ebx.Values ) e.Data = FileSystem.Placed( e.Data );
		foreach ( var e in Res.Values ) e.Data = FileSystem.Placed( e.Data );
		foreach ( var c in Chunks.Values ) c.Data = FileSystem.Placed( c.Data );

		Log?.Invoke( $"Indexed {Ebx.Count} ebx, {Res.Count} res, {Chunks.Count} chunks from {Bundles.Count} bundles in {watch.ElapsedMilliseconds} ms" );
		SaveIndex();
	}

	// A bundle that loads just the end of a chunk says which of its stored bytes hold it, whoever has the whole.
	void NoteEnd( ChunkAssetInfo chunk, BundleChunkEntry entry )
	{
		if ( chunk.End is not null || entry.RangeEnd <= entry.RangeStart || entry.RangeStart <= 0 || entry.LogicalOffset == 0 || entry.Data.IsPatched || entry.Data != chunk.Data ) return;
		if ( FileSystem.Placed( entry.Data ) is not { IsRaw: true } whole || entry.RangeEnd > whole.Size ) return;
		// Its blocks hold 64 KB each, and the range starts with the block the end starts in.
		chunk.End = new ChunkEnd( DataRef.Raw( whole.File, whole.Offset + entry.RangeStart, entry.RangeEnd - entry.RangeStart ), entry.LogicalOffset & ~0xFFFFu );
	}

	// A cache that outlives this database, by key. Null: no cache.
	public Func<string, byte[]> LoadCache;

	public Action<string, byte[]> SaveCache;

	string _fingerprint;

	// Changes whenever any EBX does (a game update).
	string Fingerprint()
	{
		if ( _fingerprint is not null ) return _fingerprint;
		ulong h = 14695981039346656037;
		void Mix( string text ) { foreach ( char c in text ) h = (h ^ c) * 1099511628211; }
		foreach ( var e in Ebx.Values ) { Mix( e.Name ); Mix( e.Data.ToString() ); }
		return _fingerprint = $"{Ebx.Count}-{h:x16}";
	}

	public string CacheKey( string name ) => $"{name}-{Fingerprint()}";

	public EbxPartition GetPartition( string name )
	{
		var data = GetEbxData( name );
		return data is null ? null : new EbxReader( data ).ReadPartition();
	}

	public byte[] GetEbxData( EbxAssetInfo info ) =>
		ReadKept( info, info.OriginalSize, () => FileSystem.GetData( info.Data, info.Data.IsPatched ? -1 : (int)info.OriginalSize ) );

	public byte[] GetEbxData( string name ) => Ebx.TryGetValue( name, out var info ) ? GetEbxData( info ) : null;

	// Warms the OS file cache with these meshes' data, read in disk order.
	public void PrefetchMeshes( IEnumerable<string> meshes )
	{
		if ( FileSystem is not CasFileSystemBase cas ) return;
		var watch = System.Diagnostics.Stopwatch.StartNew();
		var res = meshes.Distinct( StringComparer.OrdinalIgnoreCase ).Select( m => Res.GetValueOrDefault( m ) ).Where( r => r is not null ).ToList();
		long bytes = cas.Prefetch( res.Select( r => r.Data ) );
		var chunks = new List<DataRef>();
		foreach ( var r in res )
		{
			try
			{
				foreach ( var lod in ReadMeshSet( r ).Lods.Take( 1 ) )
					if ( lod.ChunkId != Guid.Empty && Chunks.TryGetValue( lod.ChunkId, out var chunk ) ) chunks.Add( chunk.Data );
			}
			catch { }
		}
		bytes += cas.Prefetch( chunks );
		Log?.Invoke( $"Prefetched {res.Count} meshes: {bytes / (1024 * 1024)} MB in {watch.ElapsedMilliseconds} ms" );
	}

	public byte[] GetResData( ResAssetInfo info ) => TakeAhead( info ) ?? ReadRes( info );

	byte[] ReadRes( ResAssetInfo info ) =>
		ReadKept( info, info.OriginalSize, () => FileSystem.GetData( info.Data, info.Data.IsPatched ? -1 : (int)info.OriginalSize ) );

	public byte[] GetChunkData( Guid id ) => TakeAhead( id ) ?? (Chunks.TryGetValue( id, out var info ) ? FileSystem.GetData( info.Data ) : null);

	readonly Dictionary<Type, object> _extensions = new();

	public T Extension<T>( Func<AssetDatabase, T> create ) where T : class
	{
		lock ( _extensions )
		{
			if ( _extensions.TryGetValue( typeof( T ), out var existing ) ) return (T)existing;
			var made = create( this );
			_extensions[typeof( T )] = made;
			return made;
		}
	}

	public void Dispose() => FileSystem.Dispose();
}
