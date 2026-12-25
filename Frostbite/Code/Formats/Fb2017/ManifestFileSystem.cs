using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.FileSystem;
using Frostbite.IO;

namespace Frostbite.Fb2017;

/// <summary>
/// The late Frostbite 3 layout: layout.toc lists the install chunks, each a folder of archives with a catalog of the hashes in
/// them, and points to a manifest that places every bundle and loose chunk in those archives.
/// </summary>
public sealed class ManifestFileSystem( IGameFileSource source ) : CasFileSystemBase( source )
{
	const string Layout = "layout.toc", Catalog = "cas.cat", CatalogTag = "NyanNyanNyanNyan";

	readonly record struct Place( int File, uint Offset, int Size );

	// The install chunks' folders that have archives, in the order the manifest numbers them.
	readonly List<string> _folders = new();
	readonly List<(int NameHash, Place Header)> _bundles = new();
	readonly Dictionary<Guid, Place> _chunks = new();
	int _bundleCount;

	static string Root( bool patch ) => patch ? "Patch" : "Data";

	public override string Describe() => $"{_folders.Count} catalogs, {CasEntries.Count} CAS resources, {_bundleCount} manifest bundles, {_chunks.Count} manifest chunks";

	DbObject ReadLayout()
	{
		var original = ReadTocFile( $"{Root( false )}/{Layout}" ) ?? throw new System.IO.FileNotFoundException( $"{Root( false )}/{Layout} not found" );
		// A patch's layout is whole, so it stands in for the original.
		var layout = ReadTocFile( $"{Root( true )}/{Layout}" ) ?? original;
		if ( _folders.Count == 0 ) _folders.AddRange( ArchiveFolders( layout ) );
		return layout;
	}

	// The layouts name the manifest by its hash.
	public override string Version()
	{
		ReadLayout();
		var hash = new FileHash( Source );
		foreach ( var patch in new[] { false, true } )
		{
			hash.Contents( $"{Root( patch )}/{Layout}" );
			foreach ( var folder in _folders ) hash.Length( $"{Root( patch )}/{folder}/{Catalog}" );
		}
		return hash.ToString();
	}

	public override void Initialize( Action<string> log )
	{
		var layout = ReadLayout();
		for ( int folder = 0; folder < _folders.Count; folder++ )
			foreach ( var patch in new[] { false, true } )
				ReadCatalog( folder, patch );

		if ( layout.GetObject( "manifest" ) is { } manifest ) ReadManifest( manifest );
	}

	IEnumerable<string> ArchiveFolders( DbObject layout )
	{
		if ( layout.GetObject( "installManifest" ) is not { } install ) return new[] { "" };
		return install.GetList( "installChunks" )
			.Where( chunk => !chunk.Get<bool>( "testDLC" ) )
			.Select( chunk => (Folder: $"win32/{chunk.Get<string>( "name" )}", Listed: chunk.GetObject( "files" ) is { IsList: true, Items.Count: > 0 }) )
			.Where( chunk => chunk.Listed || Source.FileExists( $"{Root( true )}/{chunk.Folder}/{Catalog}" ) || Source.FileExists( $"{Root( false )}/{chunk.Folder}/{Catalog}" ) )
			.Select( chunk => chunk.Folder );
	}

	int ArchiveId( int folder, int archive, bool patch ) => FileId( $"{Root( patch )}/{_folders[folder]}/cas_{archive:D2}.cas" );

	// A tag and three counts, padded to 40 bytes; then 36 bytes for each entry, and 60 for each patched one.
	void ReadCatalog( int folder, bool patch )
	{
		const int Header = 40, EntrySize = 36, PatchedSize = 60, HashSize = 20;

		var path = $"{Root( patch )}/{_folders[folder]}/{Catalog}";
		if ( !Source.FileExists( path ) ) return;

		var data = ReadAll( path );
		var view = new ByteView( data );
		int start = SignedHeaderSize( data );
		if ( view.Text( start, CatalogTag.Length ) != CatalogTag ) return;

		int entries = view.I32( start + 16 ), patched = view.I32( start + 20 );
		int at = start + Header;
		for ( int i = 0; i < entries; i++, at += EntrySize )
		{
			// Only whole entries: one with a logical offset is a part of one.
			bool whole = view.U32( at + HashSize + 8 ) == 0;
			if ( !whole || CasEntries.ContainsKey( view.Sha1( at ) ) ) continue;
			CasEntries.Add( view.Sha1( at ), (ArchiveId( folder, view.U8( at + HashSize + 12 ), patch ), view.U32( at + HashSize ), view.I32( at + HashSize + 4 )) );
		}

		for ( int i = 0; i < patched; i++, at += PatchedSize )
			CasPatches.TryAdd( view.Sha1( at ), (view.Sha1( at + HashSize ), view.Sha1( at + HashSize * 2 )) );
	}

	// An archive as the manifest names it: its number less one in the low byte, a bit for the patch's, and from bit 12 its
	// folder's place in the list, from 1.
	int ArchiveId( int reference ) => ArchiveId( (reference >> 12) - 1, (reference & 0xFF) + 1, (reference & 0x100) != 0 );

	// Three counts, then places (16 bytes each), bundles (20) and chunks (20), the last two naming places by index.
	void ReadManifest( DbObject manifest )
	{
		const int Header = 12, PlaceSize = 16, BundleSize = 20, ChunkSize = 20;

		var view = new ByteView( ReadRaw( ArchiveId( manifest.Get<int>( "file" ) ), manifest.Get<long>( "offset" ), (int)manifest.Get<long>( "size" ) ) );
		int places = view.I32( 0 ), chunks = view.I32( 8 );
		_bundleCount = view.I32( 4 );

		Place PlaceAt( int index )
		{
			if ( (uint)index >= (uint)places ) throw new System.IO.InvalidDataException( $"manifest has no place {index}" );
			int at = Header + index * PlaceSize;
			return new Place( view.I32( at ), view.U32( at + 4 ), (int)view.I64( at + 8 ) );
		}

		int bundleTable = Header + places * PlaceSize;
		for ( int i = 0; i < _bundleCount; i++ )
		{
			int at = bundleTable + i * BundleSize;
			// A bundle's first place is its header; the rest hold what the header lists, found by hash.
			if ( view.I32( at + 8 ) > 0 ) _bundles.Add( (view.I32( at ), PlaceAt( view.I32( at + 4 ) )) );
		}

		int chunkTable = bundleTable + _bundleCount * BundleSize;
		for ( int i = 0; i < chunks; i++ )
		{
			int at = chunkTable + i * ChunkSize;
			_chunks.TryAdd( view.Guid( at ), PlaceAt( view.I32( at + 16 ) ) );
		}
	}

	public override IEnumerable<BundleData> EnumerateBundles( Action<string> log )
	{
		const int MaxReported = 5;
		int failed = 0;
		foreach ( var (nameHash, header) in _bundles )
		{
			BundleData bundle = null;
			try
			{
				bundle = BinaryBundle.Read( ReadRaw( ArchiveId( header.File ), header.Offset, header.Size ) );
				bundle.Name = $"{nameHash:x8}";
			}
			catch ( Exception e )
			{
				if ( failed++ < MaxReported ) log?.Invoke( $"Failed to read bundle {nameHash:x8}: {e.Message}" );
			}
			if ( bundle is not null ) yield return bundle;
		}

		var loose = new BundleData { Name = "<manifest chunks>" };
		loose.Chunks.AddRange( _chunks.Select( c => new BundleChunkEntry { Id = c.Key, Data = DataRef.Raw( ArchiveId( c.Value.File ), c.Value.Offset, c.Value.Size ) } ) );
		yield return loose;
	}
}
