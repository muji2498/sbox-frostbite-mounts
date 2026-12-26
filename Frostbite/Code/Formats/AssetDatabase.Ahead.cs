using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Frostbite.FileSystem;

namespace Frostbite;

public sealed partial class AssetDatabase
{
	// Chunks (by id), parts of them, and resources (by their info) decoded ahead of their reader, each taken once: a
	// reader that gets there first decodes it itself.
	readonly ConcurrentDictionary<object, Lazy<byte[]>> _ahead = new();
	long _aheadBytes;

	/// <summary>Decoded bytes held ahead of their readers before the decoders wait for them to catch up.</summary>
	public long AheadBudget { get; set; } = 1536L * 1024 * 1024;

	/// <summary>How many threads decode ahead.</summary>
	public int AheadWorkers { get; set; } = 6;

	/// <summary>Runs work on a worker thread; without one, nothing is decoded ahead.</summary>
	public Func<Action, Task> RunOnWorker { get; set; }

	/// <summary>What a shader's reading asks of a texture; without one, no material is worked out ahead.</summary>
	public Func<string, Dxbc.SurfaceTexture> TextureInfo { get; set; }

	// Mesh sections decoded ahead from their LOD buffers, by buffer and place in it.
	readonly ConcurrentDictionary<(Guid, uint, uint, uint), Lazy<Resources.DecodedSection>> _sectionsAhead = new();

	// A mesh section to decode ahead, once its LOD buffer is.
	sealed record SectionAhead( Resources.MeshSetLod Lod, Resources.MeshSetSection Section );

	// What a section's shader makes of its textures, to be worked out ahead: whoever opens the mesh's materials after has it there.
	sealed record RecipeAhead( IMeshMaterials Materials, Resources.MeshSetSection Section, bool Colour );

	void WorkOut( RecipeAhead recipe )
	{
		try
		{
			if ( recipe.Colour ) recipe.Materials.Recipe( recipe.Section, TextureInfo, null );
			if ( recipe.Materials.ReadsShaderGraphs ) recipe.Materials.Emission( recipe.Section, TextureInfo, null );
		}
		catch { }
	}

	static (Guid, uint, uint, uint) KeyOf( Resources.MeshSetLod lod, Resources.MeshSetSection section ) =>
		(lod.ChunkId, section.VertexOffset, section.StartIndex, section.VertexCount);

	// Roughly what a decoded section holds: positions, normals, tangents, two sets of coordinates, bones, and its indices.
	static long SizeOf( Resources.MeshSetSection section ) => section.VertexCount * 96L + section.PrimitiveCount * 12L;

	Resources.DecodedSection TakeSectionAhead( Resources.MeshSetLod lod, Resources.MeshSetSection section )
	{
		if ( _sectionsAhead.IsEmpty || lod.ChunkId == Guid.Empty || !_sectionsAhead.TryRemove( KeyOf( lod, section ), out var ready ) ) return null;
		var decoded = ready.Value;
		Interlocked.Add( ref _aheadBytes, -SizeOf( section ) );
		Taken();
		return decoded;
	}

	// Decodes a section from its buffer while the buffer is still held ahead; once its reader has taken that, it's past here.
	bool DecodeSectionAhead( SectionAhead ahead )
	{
		if ( !_ahead.TryGetValue( ahead.Lod.ChunkId, out var buffer ) ) return false;
		var lazy = new Lazy<Resources.DecodedSection>( () =>
		{
			Interlocked.Add( ref _aheadBytes, SizeOf( ahead.Section ) );
			try { return buffer.Value is { } data ? Resources.MeshDecoder.Decode( data, ahead.Lod, ahead.Section, ahead.Lod.BonesThroughSectionList ) : null; }
			catch { return null; }
		} );
		if ( !_sectionsAhead.TryAdd( KeyOf( ahead.Lod, ahead.Section ), lazy ) ) return false;
		_ = lazy.Value;
		return true;
	}

	// Signalled as readers take decoded bytes, so decoders waiting for room look again.
	readonly SemaphoreSlim _taken = new( 0, 1 );

	void Taken()
	{
		if ( _taken.CurrentCount > 0 ) return;
		try { _taken.Release(); }
		catch ( SemaphoreFullException ) { }
	}

	byte[] TakeAhead( object key )
	{
		if ( _ahead.IsEmpty || !_ahead.TryRemove( key, out var ready ) ) return null;
		var data = ready.Value;
		Interlocked.Add( ref _aheadBytes, -(data?.Length ?? 0) );
		Taken();
		return data;
	}

	byte[] Decode( object key ) => key switch
	{
		Guid id => Chunks.TryGetValue( id, out var info ) ? FileSystem.GetData( info.Data ) : null,
		ChunkPart part => Decode( part ),
		ResAssetInfo res => ReadRes( res ),
		_ => null,
	};

	bool DecodeDataAhead( object key )
	{
		// What can't be read is left for its reader to say so.
		var lazy = new Lazy<byte[]>( () =>
		{
			byte[] data = null;
			try { data = Decode( key ); }
			catch { }
			Interlocked.Add( ref _aheadBytes, data?.Length ?? 0 );
			return data;
		} );
		if ( !_ahead.TryAdd( key, lazy ) ) return false;
		_ = lazy.Value;
		return true;
	}

	// Drops what was decoded for a reader that has no use for it. False if it was read.
	bool DropAhead( object key )
	{
		if ( key is SectionAhead section )
		{
			if ( !_sectionsAhead.ContainsKey( KeyOf( section.Lod, section.Section ) ) ) return false;
			TakeSectionAhead( section.Lod, section.Section );
			return true;
		}
		if ( !_ahead.ContainsKey( key ) ) return false;
		TakeAhead( key );
		return true;
	}

	/// <summary>
	/// Reads meshes on worker threads, as many at a time as <paramref name="next"/> names, until it names none: their data is
	/// fetched in the order it lies on the disk, and all that each reads as it loads decoded, but for the textures that
	/// <paramref name="loaded"/> says are there already. Each is given out once it's ready, so whoever loads it never waits
	/// for the game's files.
	/// </summary>
	public AssetsAhead ReadAhead( Func<IReadOnlyList<string>> next, Func<string, bool> loaded, long budget ) =>
		new( this, next, mesh => ReadsOfMesh( mesh, name => !loaded( name ) ), budget );

	// How many assets' data is fetched from the disk at a time.
	const int ReadAtOnce = 32;

	/// <summary>Reads meshes ahead likewise, in about the order given.</summary>
	public AssetsAhead ReadAhead( IReadOnlyList<string> meshes, Func<string, bool> loaded, long budget ) => ReadAhead( InLots( meshes ), loaded, budget );

	/// <summary>Reads textures ahead likewise.</summary>
	public AssetsAhead ReadTexturesAhead( IReadOnlyList<string> textures, long budget ) =>
		new( this, InLots( textures ), name => ReadsOfTexture( name ).ToList(), budget );

	static Func<IReadOnlyList<string>> InLots( IReadOnlyList<string> names )
	{
		int at = 0;
		return () => names.Skip( at++ * ReadAtOnce ).Take( ReadAtOnce ).ToList();
	}

	/// <summary>
	/// What a mesh reads as it loads: its mesh set and LOD buffers, its material source's data (shader blocks, where
	/// present), then the textures its materials list, and its asset imports, that are wanted.
	/// </summary>
	List<object> ReadsOfMesh( string mesh, Func<string, bool> wanted )
	{
		var keys = new List<object>();
		if ( !Res.TryGetValue( mesh, out var res ) ) return keys;
		try
		{
			keys.Add( res );
			keys.AddRange( Formats.Materials?.Reads( this, mesh ) ?? Array.Empty<ResAssetInfo>() );
			var meshSet = ReadMeshSet( res );
			foreach ( var lod in meshSet.Lods ) keys.Add( lod.ChunkId );
			// Its drawn sections, decoded from those buffers.
			foreach ( var lod in meshSet.Lods.Where( l => l.ChunkId != Guid.Empty ) )
				foreach ( var section in lod.Sections )
					if ( !string.IsNullOrEmpty( section.MaterialName ) && section.PrimitiveCount > 0 && section.VertexCount > 0 && section.IsTriangles )
						keys.Add( new SectionAhead( lod, section ) );

			var names = new List<string>();
			if ( meshSet.Lods.FirstOrDefault() is { } first )
			{
				var materials = Formats.Materials?.Open( this, mesh, false, null );
				for ( int s = 0; materials is not null && s < first.Sections.Count; s++ )
				{
					var candidates = materials.Candidates( first.Sections[s], s, out bool compiled );
					var named = materials.Named( first.Sections[s] );
					var color = NamedMaps.Color( named, Conventions );
					// Textures that only lie near the mesh are gone by where nothing names its own.
					if ( compiled || materials.ListsSectionTextures || color is null ) names.AddRange( candidates );
					// A map that's named is drawn as it is.
					if ( TextureInfo is not null && (compiled || materials.ReadsShaderGraphs) ) keys.Add( new RecipeAhead( materials, first.Sections[s], compiled && color is null ) );
					if ( color is null ) continue;
					names.Add( color );
					if ( NamedMaps.Normal( named ) is { } normal ) names.Add( normal );
					if ( Conventions.SmoothnessMapParameter is { } parameter && NamedMaps.Of( named, parameter ) is { } smoothness ) names.Add( smoothness );
				}
			}
			if ( GetEbxData( mesh ) is { } ebx )
				names.AddRange( new Ebx.EbxReader( ebx ).Imports.Select( i => ResolveFileGuid( i.FileGuid ) ).Where( n => n is not null ) );
			keys.AddRange( names.Distinct( StringComparer.OrdinalIgnoreCase ).Where( wanted ).SelectMany( ReadsOfTexture ) );
		}
		catch { }
		return keys;
	}

	// What a texture reads as it loads: its resource, then the texels that are drawn.
	IEnumerable<object> ReadsOfTexture( string name )
	{
		if ( !Res.TryGetValue( name, out var texture ) || !IsTexture( texture ) ) yield break;
		yield return texture;
		var header = ReadTexture( texture );
		yield return PartFrom( header, DrawnMip( name, header ) ) is { } part ? part : header.ChunkId;
	}

	/// <summary>Reads resources in the order they lie on the disk, so that reading each for real is quick.</summary>
	public void Fetch( IEnumerable<string> resources ) => Fetch( resources.Distinct( StringComparer.OrdinalIgnoreCase ).Select( r => (object)Res.GetValueOrDefault( r ) ), default );

	// Reads what keys name in the order it lies on the disk, for the system's file cache to give back as each is decoded.
	void Fetch( IEnumerable<object> keys, CancellationToken stop )
	{
		if ( FileSystem is not CasFileSystemBase cas ) return;
		DataRef? PlaceOf( object key ) => key switch
		{
			Guid id => Chunks.TryGetValue( id, out var chunk ) ? chunk.Data : null,
			ChunkPart part => Chunks.TryGetValue( part.Id, out var whole ) ? whole.End is { } end && part.From >= end.Offset ? end.Data : whole.Data : null,
			ResAssetInfo res => IsKept( res ) ? null : res.Data,
			EbxAssetInfo ebx => IsKept( ebx ) ? null : ebx.Data,
			_ => null,
		};
		cas.Prefetch( keys.Select( PlaceOf ).Where( place => place is not null ).Select( place => place.Value ), stop );
	}

	/// <summary>
	/// What <paramref name="read"/> makes of each of many assets, for those it can read, gone through in the order they lie on the disk.
	/// </summary>
	internal Dictionary<EbxAssetInfo, T> ReadEach<T>( IReadOnlyList<EbxAssetInfo> assets, Func<EbxAssetInfo, T> read )
	{
		// How many are fetched at a time. Each time goes through the game's own files and then the patch's, so few times are quicker.
		const int AtOnce = 16384;
		var results = new Dictionary<EbxAssetInfo, T>( assets.Count );
		var order = FileSystem is CasFileSystemBase cas ? cas.InOrder( assets, e => e.Data ) : assets;
		for ( int i = 0; i < order.Count; i++ )
		{
			if ( i % AtOnce == 0 ) Fetch( order.Skip( i ).Take( AtOnce ), default );
			try { results[order[i]] = read( order[i] ); }
			catch { }
		}
		return results;
	}

	/// <summary>
	/// Assets being read on worker threads, given out as they're ready to load: what one leaves unread is dropped when the
	/// next is asked for. Disposing stops the reading.
	/// </summary>
	public sealed class AssetsAhead : IDisposable
	{
		// An asset with what it reads.
		sealed record Reads( string Asset, List<object> Keys );

		readonly AheadSession _session;
		readonly ConcurrentQueue<Reads> _ready = new();
		readonly SemaphoreSlim _given = new( 0 );
		Reads _last;

		internal AssetsAhead( AssetDatabase db, Func<IReadOnlyList<string>> next, Func<string, List<object>> readsOf, long budget )
		{
			IEnumerable<Reads> Order()
			{
				while ( next() is { Count: > 0 } assets )
				{
					db.Fetch( assets.Select( a => (object)db.Res.GetValueOrDefault( a ) ).Concat( assets.Select( a => db.Ebx.GetValueOrDefault( a ) ) ), _session.Stopping );
					var reads = assets.Select( a => new Reads( a, readsOf( a ) ) ).ToList();
					db.Fetch( reads.SelectMany( r => r.Keys ), _session.Stopping );
					foreach ( var read in reads ) yield return read;
				}
			}
			void Read( Reads read )
			{
				try { foreach ( var key in read.Keys ) _session.Decode( key ); }
				finally { _ready.Enqueue( read ); _given.Release(); }
			}
			// Full only while there's one to load: what's held then makes room.
			_session = new AheadSession( db, () => !_ready.IsEmpty && Interlocked.Read( ref db._aheadBytes ) > budget );
			_session.Start( Order(), Read );
		}

		/// <summary>One that's ready to load, if any is.</summary>
		public bool TryTake( out string asset )
		{
			if ( _last is not null ) foreach ( var key in _last.Keys ) _session.Drop( key );
			asset = _ready.TryDequeue( out _last ) ? _last.Asset : null;
			return asset is not null;
		}

		/// <summary>The next that's ready to load, waited for; null once there are no more.</summary>
		public string Take()
		{
			while ( true )
			{
				bool finished = _session.Finished;
				if ( TryTake( out var asset ) ) return asset;
				if ( finished ) return null;
				_given.Wait( 50 );
			}
		}

		/// <summary>Whether every one has been given out.</summary>
		public bool Finished => _session.Finished && _ready.IsEmpty;

		public void Dispose() => _session.Dispose();
	}

	// Worker threads that go through an order of assets, decoding what each reads for a reader still to come.
	sealed class AheadSession( AssetDatabase db, Func<bool> full ) : IDisposable
	{
		readonly CancellationTokenSource _stop = new();
		readonly SemaphoreSlim _finished = new( 0 );
		// What's been decoded, by key, and whether it was here that it was.
		readonly ConcurrentDictionary<object, Lazy<bool>> _decoded = new();
		int _workers;
		long _working;
		int _dropped;

		public CancellationToken Stopping => _stop.Token;
		public bool Finished => Interlocked.Read( ref _working ) == 0;

		public void Start<T>( IEnumerable<T> all, Action<T> each )
		{
			if ( db.RunOnWorker is null ) return;
			var order = all.GetEnumerator();
			_working = _workers = Math.Max( 1, db.AheadWorkers );
			for ( int i = 0; i < _workers; i++ ) db.RunOnWorker( Work );

			// Each worker hands its place on to a fresh task every so often, rather than hold a pool thread the whole while.
			void Work()
			{
				var spell = System.Diagnostics.Stopwatch.StartNew();
				bool handedOn = false;
				try
				{
					while ( !_stop.IsCancellationRequested )
					{
						if ( spell.ElapsedMilliseconds > 500 ) { handedOn = true; db.RunOnWorker( Work ); return; }
						T item;
						lock ( order )
						{
							if ( _stop.IsCancellationRequested || !order.MoveNext() ) return;
							item = order.Current;
						}
						each( item );
					}
				}
				catch ( Exception e ) { db.Log?.Invoke( $"Decoding ahead stopped: {e.Message}" ); }
				finally
				{
					if ( !handedOn ) { Interlocked.Decrement( ref _working ); _finished.Release(); }
				}
			}
		}

		/// <summary>Decodes what a key names, once: whoever names it again waits until it's there.</summary>
		public void Decode( object key )
		{
			if ( key is Guid id && !db.Chunks.ContainsKey( id ) || key is not (Guid or ResAssetInfo or SectionAhead or ChunkPart or RecipeAhead) ) return;
			_ = _decoded.GetOrAdd( key, k => new Lazy<bool>( () =>
			{
				// Ahead of the readers by as much as is allowed, it waits for them to take some.
				while ( full() && !_stop.IsCancellationRequested ) db._taken.Wait( 20 );
				if ( k is not RecipeAhead recipe ) return k is SectionAhead section ? db.DecodeSectionAhead( section ) : db.DecodeDataAhead( k );
				db.WorkOut( recipe );
				return false;
			} ) ).Value;
		}

		/// <summary>Drops what was decoded here for a key if nothing has read it.</summary>
		public void Drop( object key )
		{
			if ( _decoded.TryGetValue( key, out var decoded ) && decoded is { IsValueCreated: true, Value: true } && db.DropAhead( key ) ) _dropped++;
		}

		public void Dispose()
		{
			if ( _stop.IsCancellationRequested ) return;
			bool finished = Finished;
			_stop.Cancel();
			for ( int i = 0; i < _workers; i++ ) _finished.Wait();
			int decoded = 0;
			foreach ( var (key, done) in _decoded )
			{
				if ( !done.Value ) continue;
				decoded++;
				if ( db.DropAhead( key ) ) _dropped++;
			}
			if ( _workers > 0 ) db.Log?.Invoke( $"Decoded ahead {decoded}, read {decoded - _dropped} of them" + (finished ? "" : ", not all started") );
			_finished.Dispose();
			_stop.Dispose();
		}
	}
}
