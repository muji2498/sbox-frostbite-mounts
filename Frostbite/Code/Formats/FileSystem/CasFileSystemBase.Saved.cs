using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Frostbite.IO;

namespace Frostbite.FileSystem;

public abstract partial class CasFileSystemBase
{
	/// <summary>A cache that outlives this, by key, for what takes long to find in the files. Null: none.</summary>
	public Func<string, byte[]> LoadCache { get; set; }
	public Action<string, byte[]> SaveCache { get; set; }

	public abstract string Version();

	/// <summary>Files' contents, or for long ones their lengths, boiled down to a number.</summary>
	protected sealed class FileHash( IGameFileSource source )
	{
		ulong _hash;

		public void Contents( string path )
		{
			if ( !source.FileExists( path ) ) { Add( -1 ); return; }
			using var stream = source.OpenRead( path );
			var bytes = new byte[stream.Length];
			stream.ReadExactly( bytes );
			_hash = CityHash.Hash64( bytes, _hash );
		}

		public void Length( string path )
		{
			if ( !source.FileExists( path ) ) { Add( -1 ); return; }
			using var stream = source.OpenRead( path );
			Add( stream.Length );
		}

		void Add( long value ) => _hash = CityHash.Hash64( BitConverter.GetBytes( value ), _hash );

		public override string ToString() => $"{_hash:x16}";
	}

	public DataRef Placed( in DataRef data ) =>
		data.IsListed ? WholeBundles[data.Bundle].Place( (int)data.Offset ) :
		!data.IsRaw && !data.InPatchedBundle && !data.IsPatched && !CasPatches.ContainsKey( data.Sha1 ) && CasEntries.TryGetValue( data.Sha1, out var at )
			? DataRef.Raw( at.File, at.Offset, at.Size ) : data;

	public void Find( IEnumerable<DataRef> used )
	{
		// The last used of each bundle's assets: the way to it goes past the others.
		var last = new Dictionary<int, int>();
		foreach ( var data in used )
			if ( data.IsListed ) last[data.Bundle] = Math.Max( last.GetValueOrDefault( data.Bundle ), (int)data.Offset );
		foreach ( var (bundle, asset) in last.Select( l => (Bundle: WholeBundles[l.Key], Asset: l.Value) ).OrderBy( l => l.Bundle.File ).ThenBy( l => l.Bundle.Data ) )
			bundle.Place( asset );
	}

	public void Save( BinaryWriter to, IEnumerable<DataRef> used )
	{
		// Of the entries found by hash only those a patch is made from are still asked for so: the rest are placed.
		var patches = used.Where( d => d.IsPatched ).Select( d => (Of: default( Sha1 ), Base: d.Sha1, d.Delta) )
			.Concat( used.Where( d => !d.IsRaw && !d.InPatchedBundle && !d.IsPatched && CasPatches.ContainsKey( d.Sha1 ) )
				.Select( d => (Of: d.Sha1, CasPatches[d.Sha1].Base, CasPatches[d.Sha1].Delta) ) ).Distinct().ToList();
		var entries = patches.SelectMany( p => new[] { p.Base, p.Delta } ).Distinct().Where( CasEntries.ContainsKey ).ToList();

		lock ( _fileLock )
		{
			to.Write( _files.Count );
			foreach ( var file in _files ) to.Write( file );
		}
		to.Write( entries.Count );
		foreach ( var entry in entries )
		{
			var (file, offset, size) = CasEntries[entry];
			entry.Write( to );
			to.Write( file ); to.Write( offset ); to.Write( size );
		}
		var named = patches.Where( p => !p.Of.IsZero ).ToList();
		to.Write( named.Count );
		foreach ( var (of, from, delta) in named ) { of.Write( to ); from.Write( to ); delta.Write( to ); }
		to.Write( PatchedBundles.Count );
		foreach ( var bundle in PatchedBundles ) bundle.Save( to );
	}

	public void Load( BinaryReader from )
	{
		try
		{
			// The files keep the numbers they were saved with.
			int files = from.ReadInt32();
			for ( int i = 0; i < files; i++ )
				if ( FileId( from.ReadString() ) != i ) throw new InvalidDataException( "files are numbered otherwise" );
			for ( int left = from.ReadInt32(); left > 0; left-- ) CasEntries[ReadSha1( from )] = (from.ReadInt32(), from.ReadInt64(), from.ReadInt32());
			for ( int left = from.ReadInt32(); left > 0; left-- ) CasPatches[ReadSha1( from )] = (ReadSha1( from ), ReadSha1( from ));
			int bundles = from.ReadInt32();
			for ( int i = 0; i < bundles; i++ ) PatchedBundles.Add( PatchedBundle.Load( this, i, from ) );
		}
		catch
		{
			CasEntries.Clear();
			CasPatches.Clear();
			PatchedBundles.Clear();
			throw;
		}
	}

	internal static Sha1 ReadSha1( BinaryReader from ) => new( from.ReadBytes( 20 ), 0 );

	/// <summary>Keeps in the cache where the blocks of patched bundles are, as far as they've been walked.</summary>
	public void SaveWalks()
	{
		if ( SaveCache is null ) return;
		foreach ( var bundle in PatchedBundles ) bundle.SaveWalk();
	}
}
