using System;
using System.IO;
using System.Linq;
using Frostbite.FileSystem;

namespace Frostbite;

public sealed partial class AssetDatabase
{
	// Goes up when what's written changes.
	const int IndexFormat = 1;

	string _version;

	// Going through every bundle takes a while on a hard drive, so what they list is kept until the game's files change.
	string IndexKey => $"frostbite-index-{IndexFormat}-{_version ??= FileSystem.Version()}";

	void SaveIndex()
	{
		if ( SaveCache is null ) return;
		try
		{
			var data = new MemoryStream();
			var w = new BinaryWriter( data );
			w.Write( Fingerprint() );
			w.Write( Bundles.Count );
			foreach ( var bundle in Bundles ) w.Write( bundle ?? "" );

			w.Write( Ebx.Count );
			foreach ( var e in Ebx.Values ) { w.Write( e.Name ); Write( w, e.Data ); w.Write( e.OriginalSize ); w.Write( e.BundleIndex ); }
			w.Write( Res.Count );
			foreach ( var e in Res.Values )
			{
				w.Write( e.Name ); Write( w, e.Data ); w.Write( e.OriginalSize ); w.Write( e.ResType ); w.Write( e.ResRid );
				w.Write( e.ResMeta?.Length ?? 0 );
				if ( e.ResMeta is not null ) w.Write( e.ResMeta );
			}
			w.Write( Chunks.Count );
			foreach ( var c in Chunks.Values )
			{
				w.Write( c.Id.ToByteArray() ); Write( w, c.Data ); w.Write( c.LogicalOffset ); w.Write( c.LogicalSize );
				w.Write( c.End is not null );
				if ( c.End is { } end ) { Write( w, end.Data ); w.Write( end.Offset ); }
			}
			FileSystem.Save( w, Ebx.Values.Select( e => e.Data ).Concat( Res.Values.Select( e => e.Data ) ).Concat( Chunks.Values.Select( c => c.Data ) ).ToList() );
			SaveCache( IndexKey, data.ToArray() );
		}
		catch ( Exception e ) { Log?.Invoke( $"Couldn't save the index: {e.Message}" ); }
	}

	bool LoadIndex()
	{
		if ( LoadCache is null ) return false;
		var watch = System.Diagnostics.Stopwatch.StartNew();
		try
		{
			if ( LoadCache( IndexKey ) is not { Length: > 0 } data ) return false;
			var r = new BinaryReader( new MemoryStream( data ) );
			_fingerprint = r.ReadString();
			for ( int left = r.ReadInt32(); left > 0; left-- ) Bundles.Add( r.ReadString() );

			int count = r.ReadInt32();
			Ebx.EnsureCapacity( count );
			for ( ; count > 0; count-- )
			{
				var e = new EbxAssetInfo { Name = r.ReadString(), Data = ReadRef( r ), OriginalSize = r.ReadUInt32(), BundleIndex = r.ReadInt32() };
				Ebx.Add( e.Name, e );
			}
			count = r.ReadInt32();
			Res.EnsureCapacity( count );
			for ( ; count > 0; count-- )
			{
				var e = new ResAssetInfo { Name = r.ReadString(), Data = ReadRef( r ), OriginalSize = r.ReadUInt32(), ResType = r.ReadUInt32(), ResRid = r.ReadUInt64() };
				if ( r.ReadInt32() is > 0 and var meta ) e.ResMeta = r.ReadBytes( meta );
				Res.Add( e.Name, e );
				if ( e.ResRid != 0 ) ResByRid.TryAdd( e.ResRid, e );
			}
			count = r.ReadInt32();
			Chunks.EnsureCapacity( count );
			for ( ; count > 0; count-- )
			{
				var c = new ChunkAssetInfo { Id = new Guid( r.ReadBytes( 16 ) ), Data = ReadRef( r ), LogicalOffset = r.ReadUInt32(), LogicalSize = r.ReadUInt32() };
				if ( r.ReadBoolean() ) c.End = new ChunkEnd( ReadRef( r ), r.ReadUInt32() );
				Chunks.Add( c.Id, c );
			}
			FileSystem.Load( r );
			Log?.Invoke( $"Loaded an index of {Ebx.Count} ebx, {Res.Count} res, {Chunks.Count} chunks from the cache in {watch.ElapsedMilliseconds} ms" );
			return true;
		}
		catch ( Exception e )
		{
			Log?.Invoke( $"Couldn't read the index in the cache: {e.Message}" );
			_fingerprint = null;
			Bundles.Clear(); Ebx.Clear(); Res.Clear(); ResByRid.Clear(); Chunks.Clear();
			return false;
		}
	}

	enum RefKind : byte { Hash, Patched, Raw, InBundle }

	static void Write( BinaryWriter w, in DataRef data )
	{
		if ( data.InPatchedBundle ) { w.Write( (byte)RefKind.InBundle ); w.Write( data.Bundle ); w.Write( data.Offset ); w.Write( data.Size ); }
		else if ( data.IsRaw ) { w.Write( (byte)RefKind.Raw ); w.Write( data.File ); w.Write( data.Offset ); w.Write( data.Size ); }
		else if ( data.IsPatched ) { w.Write( (byte)RefKind.Patched ); data.Sha1.Write( w ); data.Delta.Write( w ); }
		else { w.Write( (byte)RefKind.Hash ); data.Sha1.Write( w ); }
	}

	static DataRef ReadRef( BinaryReader r ) => (RefKind)r.ReadByte() switch
	{
		RefKind.InBundle => DataRef.Patched( r.ReadInt32(), r.ReadInt64(), r.ReadInt32() ),
		RefKind.Raw => DataRef.Raw( r.ReadInt32(), r.ReadInt64(), r.ReadInt32() ),
		RefKind.Patched => new DataRef( CasFileSystemBase.ReadSha1( r ), CasFileSystemBase.ReadSha1( r ) ),
		_ => new DataRef( CasFileSystemBase.ReadSha1( r ) ),
	};
}
