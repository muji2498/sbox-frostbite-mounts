using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Frostbite.FileSystem;

namespace Frostbite;

public sealed partial class AssetDatabase
{
	// Goes up when what's written changes.
	const int KeptFormat = 1;

	// An asset bigger than this is read from the game's files each time: it's in one place there, and few are.
	const int LargestKept = 1024 * 1024;

	// Those held now, the last begun last.
	Keeping[] _keepings = Array.Empty<Keeping>();
	readonly object _keepingLock = new();

	/// <summary>
	/// Holds the ebx and small resources read until it's disposed, so none is read twice, and keeps them in the cache under
	/// <paramref name="name"/>. A level is thousands of them all over the game's files, and finding each takes a hard drive
	/// far longer than reading it; the next time they come in one piece.
	/// </summary>
	public IDisposable KeepReads( string name )
	{
		var keeping = new Keeping( this, name );
		lock ( _keepingLock ) _keepings = _keepings.Append( keeping ).ToArray();
		return keeping;
	}

	byte[] ReadKept( object asset, uint size, Func<byte[]> read )
	{
		var keepings = _keepings;
		if ( keepings.Length == 0 || size > LargestKept ) return read();
		foreach ( var keeping in keepings )
			if ( keeping.Held.TryGetValue( asset, out var held ) ) return held.Value;
		return keepings[^1].Held.GetOrAdd( asset, new Lazy<byte[]>( read ) ).Value;
	}

	bool IsKept( object asset ) => _keepings.Any( k => k.Held.TryGetValue( asset, out var held ) && held.IsValueCreated );

	// Where in a chunk's stored bytes the part of it that's drawn starts, once decoding it has told: the rest needn't be read again.
	void LearnEnd( ChunkAssetInfo chunk, int storedBefore, long decodedBefore )
	{
		if ( chunk.End?.Offset <= decodedBefore || storedBefore <= 0 || FileSystem.Placed( chunk.Data ) is not { IsRaw: true } whole || storedBefore >= whole.Size ) return;
		chunk.End = new ChunkEnd( DataRef.Raw( whole.File, whole.Offset + storedBefore, whole.Size - storedBefore ), (uint)decodedBefore );
		var keepings = _keepings;
		if ( keepings.Length > 0 ) keepings[^1].Ends.TryAdd( chunk, 0 );
	}

	sealed class Keeping : IDisposable
	{
		readonly AssetDatabase _db;
		readonly string _key;
		int _loaded;

		public ConcurrentDictionary<object, Lazy<byte[]>> Held { get; } = new();
		public ConcurrentDictionary<ChunkAssetInfo, byte> Ends { get; } = new();

		public Keeping( AssetDatabase db, string name )
		{
			_db = db;
			_key = db.CacheKey( $"frostbite-reads-{KeptFormat}-{name.Replace( '/', '_' )}" );
			Load( name );
		}

		void Load( string name )
		{
			try
			{
				var watch = System.Diagnostics.Stopwatch.StartNew();
				if ( _db.LoadCache?.Invoke( _key ) is not { Length: > 0 } data ) return;
				var whole = new MemoryStream();
				using ( var inflate = new DeflateStream( new MemoryStream( data ), CompressionMode.Decompress ) ) inflate.CopyTo( whole );
				whole.Position = 0;
				var r = new BinaryReader( whole );
				long bytes = 0;
				for ( int left = r.ReadInt32(); left > 0; left-- )
				{
					bool ebx = r.ReadBoolean();
					var asset = r.ReadString();
					var held = r.ReadBytes( r.ReadInt32() );
					bytes += held.Length;
					object of = ebx ? _db.Ebx.GetValueOrDefault( asset ) : _db.Res.GetValueOrDefault( asset );
					if ( of is not null ) Held[of] = new Lazy<byte[]>( held );
				}
				for ( int left = r.ReadInt32(); left > 0; left-- )
				{
					var id = new Guid( r.ReadBytes( 16 ) );
					int before = r.ReadInt32();
					uint offset = r.ReadUInt32();
					if ( _db.Chunks.TryGetValue( id, out var chunk ) ) { _db.LearnEnd( chunk, before, offset ); Ends.TryAdd( chunk, 0 ); }
				}
				_loaded = Held.Count + Ends.Count;
				_db.Log?.Invoke( $"Loaded {Held.Count} assets of {name} ({bytes >> 20} MB) from the cache in {watch.ElapsedMilliseconds} ms" );
			}
			catch ( Exception e )
			{
				Held.Clear();
				_db.Log?.Invoke( $"Couldn't read the assets of {name} in the cache: {e.Message}" );
			}
		}

		public void Dispose()
		{
			lock ( _db._keepingLock ) _db._keepings = _db._keepings.Where( k => k != this ).ToArray();
			( _db.FileSystem as CasFileSystemBase )?.SaveWalks();
			// Written here and now: whoever holds the reads may have no thread left to come back to once they're done.
			if ( _db.SaveCache is not null && Held.Count + Ends.Count != _loaded ) Save();
		}

		void Save()
		{
			try
			{
				var whole = new MemoryStream();
				var w = new BinaryWriter( whole );
				var held = Held.Where( h => h.Value.IsValueCreated ).Select( h => (Asset: h.Key, Data: Read( h.Value )) ).Where( h => h.Data is not null ).ToList();
				w.Write( held.Count );
				foreach ( var (asset, bytes) in held )
				{
					w.Write( asset is EbxAssetInfo );
					w.Write( asset is EbxAssetInfo ebx ? ebx.Name : ((ResAssetInfo)asset).Name );
					w.Write( bytes.Length );
					w.Write( bytes );
				}
				var ends = Ends.Keys.Where( c => c.End is not null ).ToList();
				w.Write( ends.Count );
				foreach ( var chunk in ends )
				{
					w.Write( chunk.Id.ToByteArray() );
					w.Write( (int)(chunk.End.Data.Offset - _db.FileSystem.Placed( chunk.Data ).Offset) );
					w.Write( chunk.End.Offset );
				}

				var data = new MemoryStream();
				using ( var deflate = new DeflateStream( data, CompressionLevel.Fastest ) ) deflate.Write( whole.GetBuffer(), 0, (int)whole.Length );
				_db.SaveCache( _key, data.ToArray() );
			}
			catch ( Exception e ) { _db.Log?.Invoke( $"Couldn't keep what was read: {e.Message}" ); }
		}

		// What failed to read fails again for whoever asks for it next.
		static byte[] Read( Lazy<byte[]> held )
		{
			try { return held.Value; }
			catch { return null; }
		}
	}
}
