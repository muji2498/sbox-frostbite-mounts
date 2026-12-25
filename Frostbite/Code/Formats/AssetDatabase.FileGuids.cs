using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;
using Frostbite.FileSystem;
using Frostbite.IO;

namespace Frostbite;

public sealed partial class AssetDatabase
{
	readonly Dictionary<Guid, string> _ebxByFileGuid = new();
	readonly HashSet<string> _indexedPrefixes = new( StringComparer.Ordinal );
	readonly object _fileGuidLock = new();
	bool _triedGuidCache;

	// EBX reference other files by guid. The index is built per folder prefix on demand, or loaded whole from LoadCache.
	public string ResolveFileGuid( Guid fileGuid, params string[] prefixes )
	{
		lock ( _fileGuidLock )
		{
			if ( !_triedGuidCache ) { _triedGuidCache = true; LoadGuidCache(); }
			foreach ( var prefix in prefixes )
			{
				if ( _indexedPrefixes.Contains( "" ) || !_indexedPrefixes.Add( prefix ) ) continue;
				var watch = System.Diagnostics.Stopwatch.StartNew();
				var under = Ebx.Values.Where( e => e.Name.StartsWith( prefix, StringComparison.Ordinal ) ).ToList();
				// All the ebx there are would be too much to keep with what's being read.
				var guids = ReadEach( under, e => EbxReader.ReadFileGuid( prefix == "" ? ReadEbx( e ) : GetEbxData( e ) ) );
				// The first to have a guid keeps it.
				foreach ( var e in under )
					if ( guids.TryGetValue( e, out var guid ) ) _ebxByFileGuid.TryAdd( guid, e.Name );
				Log?.Invoke( $"Indexed file guids under '{prefix}': {under.Count} ebx in {watch.ElapsedMilliseconds} ms" );
				if ( prefix == "" ) SaveGuidCache();
			}
			return _ebxByFileGuid.GetValueOrDefault( fileGuid );
		}
	}

	string GuidCacheKey() => CacheKey( "frostbite-fileguids" );

	void LoadGuidCache()
	{
		if ( LoadCache is null ) return;
		try
		{
			var watch = System.Diagnostics.Stopwatch.StartNew();
			if ( LoadCache( GuidCacheKey() ) is not { Length: > 4 } data ) return;
			var r = new System.IO.BinaryReader( new System.IO.MemoryStream( data ) );
			int count = r.ReadInt32();
			for ( int i = 0; i < count; i++ )
			{
				var guid = new Guid( r.ReadBytes( 16 ) );
				_ebxByFileGuid.TryAdd( guid, r.ReadString() );
			}
			_indexedPrefixes.Add( "" );
			Log?.Invoke( $"Loaded {count} file guids from the cache in {watch.ElapsedMilliseconds} ms" );
		}
		catch ( Exception e )
		{
			_ebxByFileGuid.Clear();
			Log?.Invoke( $"Couldn't read the file guid cache: {e.Message}" );
		}
	}

	void SaveGuidCache()
	{
		if ( SaveCache is null ) return;
		try
		{
			var stream = new System.IO.MemoryStream();
			var w = new System.IO.BinaryWriter( stream );
			w.Write( _ebxByFileGuid.Count );
			foreach ( var (guid, name) in _ebxByFileGuid ) { w.Write( guid.ToByteArray() ); w.Write( name ); }
			SaveCache( GuidCacheKey(), stream.ToArray() );
		}
		catch ( Exception e ) { Log?.Invoke( $"Couldn't save the file guid cache: {e.Message}" ); }
	}
}
