using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.FileSystem;
using Frostbite.IO;

namespace Frostbite.Fb2013;

/// <summary>
/// The early Frostbite 3 superbundle layout.
/// </summary>
public sealed class SuperBundleFileSystem : CasFileSystemBase
{
	const string PatchRoot = "Update/Patch/Data";

	readonly List<string> _baseRoots = new();
	readonly List<string> _superBundles = new();

	public SuperBundleFileSystem( IGameFileSource source ) : base( source ) { }

	public override string Describe() => $"{_superBundles.Count} superbundles, {CasEntries.Count} CAS resources";

	void ReadLayout()
	{
		if ( _baseRoots.Count > 0 ) return;
		// DLC roots first (their superbundles only exist there), then the base game.
		for ( int i = 0; i < 16; i++ )
		{
			var root = $"Update/Xpack{i}/Data";
			if ( Source.FileExists( $"{root}/../package.mft" ) || Source.FileExists( $"Update/Xpack{i}/package.mft" ) )
				_baseRoots.Add( root );
		}
		_baseRoots.Add( "Data" );

		foreach ( var layoutPath in new[] { "Data/layout.toc", $"{PatchRoot}/layout.toc" } )
		{
			var layout = ReadTocFile( layoutPath );
			if ( layout is null ) continue;
			foreach ( var sb in layout.GetList( "superBundles" ) )
			{
				var name = sb.Get<string>( "name" );
				if ( !string.IsNullOrEmpty( name ) && !_superBundles.Contains( name, StringComparer.OrdinalIgnoreCase ) )
					_superBundles.Add( name );
			}
		}
	}

	public override string Version()
	{
		ReadLayout();
		var hash = new FileHash( Source );
		foreach ( var root in _baseRoots.Append( PatchRoot ) )
		{
			hash.Contents( root.Replace( "Data", "package.mft" ) );
			hash.Contents( $"{root}/cas.cat" );
		}
		foreach ( var superBundle in _superBundles )
			foreach ( var file in new[] { FindBase( superBundle, "toc" ), FindBase( superBundle, "sb" ), $"{PatchRoot}/{superBundle}.toc", $"{PatchRoot}/{superBundle}.sb" } )
				if ( file is not null ) hash.Length( file );
		return hash.ToString();
	}

	public override void Initialize( Action<string> log )
	{
		ReadLayout();

		// Patch catalog first so newer data wins.
		LoadCatalog( PatchRoot );
		LoadCatalog( "Data" );
	}

	void LoadCatalog( string root )
	{
		var path = $"{root}/cas.cat";
		if ( !Source.FileExists( path ) ) return;

		var data = ReadAll( path );
		var r = new DataReader( data );
		r.Position = SignedHeaderSize( data );
		if ( r.ReadSizedString( 16 ) != "NyanNyanNyanNyan" ) return;

		// These catalogs have no header counts: sha1 | offset | size | archive
		var files = new Dictionary<int, int>();
		while ( r.Remaining >= 32 )
		{
			var sha1 = r.ReadSha1();
			uint offset = r.ReadUInt32();
			uint size = r.ReadUInt32();
			int archive = r.ReadInt32() & 0xFF;

			if ( CasEntries.ContainsKey( sha1 ) ) continue;
			if ( !files.TryGetValue( archive, out int file ) )
				files[archive] = file = FileId( $"{root}/cas_{archive:D2}.cas" );
			CasEntries[sha1] = (file, offset, (int)size);
		}
	}

	string FindBase( string superBundle, string ext )
	{
		foreach ( var root in _baseRoots )
		{
			var p = $"{root}/{superBundle}.{ext}";
			if ( Source.FileExists( p ) ) return p;
		}
		return null;
	}

	public override IEnumerable<BundleData> EnumerateBundles( Action<string> log )
	{
		foreach ( var superBundle in _superBundles )
		{
			List<BundleData> bundles;
			try
			{
				bundles = ReadSuperBundle( superBundle );
			}
			catch ( Exception e )
			{
				log?.Invoke( $"Failed to read superbundle {superBundle}: {e.Message}" );
				continue;
			}

			foreach ( var b in bundles ) yield return b;
		}

		if ( _patchedDeltaBundles > 0 )
			log?.Invoke( $"Rebuilt {_patchedDeltaBundles} delta-patched bundles" );
		if ( _skippedDeltaBundles > 0 )
			log?.Invoke( $"Skipped {_skippedDeltaBundles} delta-patched non-cas bundles/chunks" );
	}

	List<BundleData> ReadSuperBundle( string superBundle )
	{
		var result = new List<BundleData>();

		var baseTocPath = FindBase( superBundle, "toc" );
		var patchTocPath = $"{PatchRoot}/{superBundle}.toc";
		bool hasPatch = Source.FileExists( patchTocPath );

		var baseToc = baseTocPath is null ? null : ReadTocFile( baseTocPath );
		var patchToc = hasPatch ? ReadTocFile( patchTocPath ) : null;
		var toc = patchToc ?? baseToc;
		if ( toc is null ) return result;

		bool isCas = toc.Get<bool>( "cas" ) || (baseToc?.Get<bool>( "cas" ) ?? false);
		var baseSb = FindBase( superBundle, "sb" );
		var patchSb = hasPatch ? $"{PatchRoot}/{superBundle}.sb" : null;

		if ( !isCas )
			return ReadNonCasSuperBundle( superBundle, baseToc, patchToc, baseSb, patchSb );

		foreach ( var entry in toc.GetList( "bundles" ) )
		{
			long offset = entry.Get<long>( "offset" );
			int size = (int)entry.Get<long>( "size" );
			bool fromBase = entry.Get<bool>( "base" ) || patchSb is null;
			var sbPath = fromBase ? baseSb : patchSb;
			if ( sbPath is null || size <= 0 ) continue;

			var raw = ReadRaw( sbPath, offset, size );
			var r = new DataReader( raw );
			var sb = DbObject.Read( r );
			if ( sb is null ) continue;

			var bundle = new BundleData { Name = entry.Get<string>( "id" ) ?? sb.Get<string>( "path" ) };

			foreach ( var e in sb.GetList( "ebx" ) )
				bundle.Ebx.Add( new BundleEbxEntry { Name = e.Get<string>( "name" ), Data = Ref( e ), OriginalSize = (uint)e.Get<long>( "originalSize" ) } );

			foreach ( var e in sb.GetList( "res" ) )
			{
				bundle.Res.Add( new BundleResEntry
				{
					Name = e.Get<string>( "name" ),
					Data = Ref( e ),
					OriginalSize = (uint)e.Get<long>( "originalSize" ),
					ResType = (uint)e.Get<int>( "resType" ),
					ResMeta = e.Get<byte[]>( "resMeta" ),
					ResRid = (ulong)e.Get<long>( "resRid" ),
				} );
			}

			foreach ( var e in sb.GetList( "chunks" ) )
			{
				bundle.Chunks.Add( new BundleChunkEntry
				{
					Id = e.Get<Guid>( "id" ),
					Data = Ref( e ),
					LogicalOffset = (uint)e.Get<int>( "logicalOffset" ),
					LogicalSize = (uint)e.Get<int>( "logicalSize" ),
					RangeStart = e.Get<int>( "rangeStart" ),
					RangeEnd = e.Get<int>( "rangeEnd" ),
				} );
			}

			result.Add( bundle );
		}

		// The patch toc only lists changed chunks, so take patch then base.
		var tocChunks = new BundleData { Name = $"{superBundle} (toc chunks)" };
		foreach ( var t in new[] { patchToc, baseToc } )
		{
			if ( t is null ) continue;
			foreach ( var c in t.GetList( "chunks" ) )
			{
				if ( c["sha1"] is Sha1 sha1 )
					tocChunks.Chunks.Add( new BundleChunkEntry { Id = c.Get<Guid>( "id" ), Data = new DataRef( sha1 ) } );
			}
		}
		if ( tocChunks.Chunks.Count > 0 ) result.Add( tocChunks );

		return result;
	}

	// Non-cas superbundles keep binary bundles followed by their data, and chunks at fixed offsets. A patched bundle is whole, kept as the base's ("base"), or a delta against it ("delta").
	List<BundleData> ReadNonCasSuperBundle( string superBundle, DbObject baseToc, DbObject patchToc, string baseSb, string patchSb )
	{
		var result = new List<BundleData>();
		var toc = patchToc ?? baseToc;

		Dictionary<string, DbObject> baseBundles = null;
		foreach ( var entry in toc.GetList( "bundles" ) )
		{
			bool fromBase = entry.Get<bool>( "base" ) || patchSb is null || patchToc is null;
			if ( entry.Get<bool>( "delta" ) && !fromBase )
			{
				baseBundles ??= BundlesById( baseToc );
				if ( ReadDelta( entry, baseBundles, baseSb, patchSb ) is { } patched ) result.Add( patched );
				else _skippedDeltaBundles++;
				continue;
			}

			var sbPath = fromBase ? baseSb : patchSb;
			long offset = entry.Get<long>( "offset" );
			int size = (int)entry.Get<long>( "size" );
			if ( sbPath is null || size <= 0 ) continue;

			var bundle = BinaryBundle.ReadWithData( ReadRaw( sbPath, offset, size ), FileId( sbPath ), offset );
			bundle.Name = entry.Get<string>( "id" );
			result.Add( bundle );
		}

		var tocChunks = new BundleData { Name = $"{superBundle} (toc chunks)" };
		void AddChunks( DbObject t, string sbPath )
		{
			if ( t is null || sbPath is null ) return;
			foreach ( var c in t.GetList( "chunks" ) )
			{
				if ( c.Get<bool>( "delta" ) ) { _skippedDeltaBundles++; continue; }
				var path = c.Get<bool>( "base" ) ? baseSb : sbPath;
				tocChunks.Chunks.Add( new BundleChunkEntry { Id = c.Get<Guid>( "id" ), Data = DataRef.Raw( FileId( path ), c.Get<long>( "offset" ), (int)c.Get<long>( "size" ) ) } );
			}
		}
		AddChunks( patchToc, patchSb );
		AddChunks( baseToc, baseSb );
		if ( tocChunks.Chunks.Count > 0 ) result.Add( tocChunks );

		return result;
	}

	int _skippedDeltaBundles;

	static Dictionary<string, DbObject> BundlesById( DbObject toc )
	{
		var bundles = new Dictionary<string, DbObject>( StringComparer.OrdinalIgnoreCase );
		if ( toc is null ) return bundles;
		foreach ( var b in toc.GetList( "bundles" ) )
			if ( b.Get<string>( "id" ) is { } id ) bundles[id] = b;
		return bundles;
	}

	BundleData ReadDelta( DbObject entry, Dictionary<string, DbObject> baseBundles, string baseSb, string patchSb )
	{
		var id = entry.Get<string>( "id" );
		if ( id is null ) return null;
		// No base copy: a bundle new in the patch, stored as a delta against nothing.
		DbObject baseEntry = null;
		bool hasBase = baseSb is not null && baseBundles.TryGetValue( id, out baseEntry );
		try
		{
			var bundle = PatchedBundle.Read( this, PatchedBundles.Count,
				FileId( patchSb ), entry.Get<long>( "offset" ), (int)entry.Get<long>( "size" ),
				hasBase ? FileId( baseSb ) : -1, hasBase ? baseEntry.Get<long>( "offset" ) : 0, hasBase ? (int)baseEntry.Get<long>( "size" ) : 0, out var patched );
			if ( bundle is null ) return null;
			PatchedBundles.Add( patched );
			bundle.Name = id;
			_patchedDeltaBundles++;
			return bundle;
		}
		catch ( Exception )
		{
			return null;
		}
	}

	int _patchedDeltaBundles;

	// casPatchType 2 is stored as a delta against a base entry.
	static DataRef Ref( DbObject e )
	{
		if ( e.Get<int>( "casPatchType" ) == 2 && e["baseSha1"] is Sha1 baseSha1 && e["deltaSha1"] is Sha1 deltaSha1 )
			return new DataRef( baseSha1, deltaSha1 );
		return new DataRef( e["sha1"] is Sha1 s ? s : default );
	}
}
