using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Frostbite;

public sealed partial class AssetDatabase
{
	// Chunks (by id), parts of them, and resources (by their info) decoded ahead of their reader, each taken once: a
	// reader that gets there first decodes it itself.
	readonly ConcurrentDictionary<object, Lazy<byte[]>> _ahead = new();
	long _aheadBytes, _aheadTaken, _aheadDecoded;

	/// <summary>Decoded bytes held ahead of their readers before the decoders wait for them to catch up.</summary>
	public long AheadBudget { get; set; } = 1536L * 1024 * 1024;

	/// <summary>How many threads decode ahead.</summary>
	public int AheadWorkers { get; set; } = 6;

	/// <summary>Runs work on a worker thread; without one, nothing is decoded ahead.</summary>
	public Func<Action, Task> RunOnWorker { get; set; }

	// Mesh sections decoded ahead from their LOD buffers, by buffer and place in it.
	readonly ConcurrentDictionary<(Guid, uint, uint, uint), Lazy<Resources.DecodedSection>> _sectionsAhead = new();

	// A mesh section to decode ahead, once its LOD buffer is.
	sealed record SectionAhead( Resources.MeshSetLod Lod, Resources.MeshSetSection Section );

	static (Guid, uint, uint, uint) KeyOf( Resources.MeshSetLod lod, Resources.MeshSetSection section ) =>
		(lod.ChunkId, section.VertexOffset, section.StartIndex, section.VertexCount);

	// Roughly what a decoded section holds: positions, normals, tangents, two sets of coordinates, bones, and its indices.
	static long SizeOf( Resources.MeshSetSection section ) => section.VertexCount * 96L + section.PrimitiveCount * 12L;

	Resources.DecodedSection TakeSectionAhead( Resources.MeshSetLod lod, Resources.MeshSetSection section )
	{
		if ( _sectionsAhead.IsEmpty || lod.ChunkId == Guid.Empty || !_sectionsAhead.TryRemove( KeyOf( lod, section ), out var ready ) ) return null;
		var decoded = ready.Value;
		Interlocked.Add( ref _aheadBytes, -SizeOf( section ) );
		Interlocked.Increment( ref _aheadTaken );
		_taken.Release();
		return decoded;
	}

	// Decodes a section from its buffer while the buffer is still held ahead; once its reader has taken that, it's past here.
	void DecodeSectionAhead( SectionAhead ahead )
	{
		if ( !_ahead.TryGetValue( ahead.Lod.ChunkId, out var buffer ) ) return;
		var lazy = new Lazy<Resources.DecodedSection>( () =>
		{
			Interlocked.Add( ref _aheadBytes, SizeOf( ahead.Section ) );
			try { return buffer.Value is { } data ? Resources.MeshDecoder.Decode( data, ahead.Lod, ahead.Section, ahead.Lod.BonesThroughSectionList ) : null; }
			catch { return null; }
		} );
		if ( _sectionsAhead.TryAdd( KeyOf( ahead.Lod, ahead.Section ), lazy ) ) { _ = lazy.Value; Interlocked.Increment( ref _aheadDecoded ); }
	}

	// Signalled as readers take decoded bytes, so decoders waiting for room look again.
	readonly SemaphoreSlim _taken = new( 0 );

	byte[] TakeAhead( object key )
	{
		if ( _ahead.IsEmpty || !_ahead.TryRemove( key, out var ready ) ) return null;
		var data = ready.Value;
		Interlocked.Add( ref _aheadBytes, -(data?.Length ?? 0) );
		Interlocked.Increment( ref _aheadTaken );
		_taken.Release();
		return data;
	}

	byte[] Decode( object key ) => key switch
	{
		Guid id => Chunks.TryGetValue( id, out var info ) ? FileSystem.GetData( info.Data ) : null,
		ChunkPart part => Decode( part ),
		ResAssetInfo res => ReadRes( res ),
		_ => null,
	};

	/// <summary>
	/// Decodes chunks (by id) and resources (by their info) on worker threads, in the order given, while the caller goes
	/// on to read them: its reads take the decoded bytes. The order is enumerated on the workers too, so it can read
	/// what it names as it goes. Disposing stops the decoders, drops what wasn't read, and says how much was.
	/// </summary>
	public IDisposable DecodeAhead( IEnumerable<object> keys )
	{
		var stop = new CancellationTokenSource();
		var finished = new SemaphoreSlim( 0 );
		Interlocked.Exchange( ref _aheadTaken, 0 );
		Interlocked.Exchange( ref _aheadDecoded, 0 );
		if ( RunOnWorker is null ) return new AheadSession( this, stop, finished, 0 );
		var seen = new HashSet<object>();
		var clock = System.Diagnostics.Stopwatch.StartNew();
		long through = 0;
		var order = keys.Where( k => k is ResAssetInfo or SectionAhead or ChunkPart || k is Guid id && id != Guid.Empty && Chunks.ContainsKey( id ) ).Where( seen.Add ).GetEnumerator();

		// Each worker hands its place on to a fresh task every so often, rather than hold a pool thread the whole while.
		void Work()
		{
			var spell = System.Diagnostics.Stopwatch.StartNew();
			bool handedOn = false;
			try
			{
				while ( !stop.IsCancellationRequested )
				{
					if ( spell.ElapsedMilliseconds > 500 ) { handedOn = true; RunOnWorker( Work ); return; }
					object key;
					lock ( order )
					{
						if ( !order.MoveNext() ) { if ( through == 0 ) through = Math.Max( 1, clock.ElapsedMilliseconds ); return; }
						key = order.Current;
					}
					// Ahead of the reader by as much as is allowed: wait a while for it to take some. What it never takes
					// (a texture a material passes over) would hold the room for good, so the wait ends.
					for ( int waited = 0; waited < 50 && Interlocked.Read( ref _aheadBytes ) > AheadBudget && !stop.IsCancellationRequested; waited++ )
						_taken.Wait( 20 );
					if ( key is SectionAhead section ) { DecodeSectionAhead( section ); continue; }
					var lazy = new Lazy<byte[]>( () =>
					{
						var data = Decode( key );
						Interlocked.Add( ref _aheadBytes, data?.Length ?? 0 );
						return data;
					} );
					if ( _ahead.TryAdd( key, lazy ) ) { _ = lazy.Value; Interlocked.Increment( ref _aheadDecoded ); }
				}
			}
			catch ( Exception e ) { Log?.Invoke( $"Decoding ahead stopped: {e.Message}" ); }
			finally { if ( !handedOn ) finished.Release(); }
		}

		int workers = Math.Max( 1, AheadWorkers );
		for ( int i = 0; i < workers; i++ ) RunOnWorker( Work );
		return new AheadSession( this, stop, finished, workers, () => through );
	}

	/// <summary>
	/// What meshes read as they load, mesh by mesh: each one's mesh set and LOD buffers, its material source's data
	/// (shader blocks, where present), then the textures its materials list, and its asset imports, that no mesh before it
	/// listed. Lazy: the names are read as it's enumerated.
	/// </summary>
	public IEnumerable<object> ReadsOfMeshes( IEnumerable<string> meshes )
	{
		var textures = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var mesh in meshes.Distinct( StringComparer.OrdinalIgnoreCase ) )
		{
			var keys = new List<object>();
			try
			{
				if ( Res.TryGetValue( mesh, out var res ) )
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
							names.AddRange( materials.Candidates( first.Sections[s], s, out _ ) );
					}
					if ( GetEbxData( mesh ) is { } ebx )
						names.AddRange( new Ebx.EbxReader( ebx ).Imports.Select( i => ResolveFileGuid( i.FileGuid ) ).Where( n => n is not null ) );
					keys.AddRange( ReadsOfTextures( names.Where( textures.Add ) ) );
				}
			}
			catch { }
			foreach ( var key in keys ) yield return key;
		}
	}

	/// <summary>What textures read as they load: each one's resource, then the texels that are drawn. Lazy, as <see cref="ReadsOfMeshes"/> is.</summary>
	public IEnumerable<object> ReadsOfTextures( IEnumerable<string> names )
	{
		foreach ( var name in names )
		{
			if ( !Res.TryGetValue( name, out var texture ) || !IsTexture( texture ) ) continue;
			yield return texture;
			var header = ReadTexture( texture );
			yield return PartFrom( header, DrawnMip( name, header ) ) is { } part ? part : header.ChunkId;
		}
	}

	sealed class AheadSession( AssetDatabase db, CancellationTokenSource stop, SemaphoreSlim finished, int workers, Func<long> through = null ) : IDisposable
	{
		public void Dispose()
		{
			stop.Cancel();
			for ( int i = 0; i < workers; i++ ) finished.Wait();
			finished.Dispose();
			if ( workers > 0 )
				db.Log?.Invoke( $"Decoded ahead {Interlocked.Read( ref db._aheadDecoded )}, read {Interlocked.Read( ref db._aheadTaken )} of them"
					+ (through?.Invoke() is > 0 and var ms ? $", all started within {ms / 1000f:0.0}s" : ", not all started") );
			db._ahead.Clear();
			db._sectionsAhead.Clear();
			Interlocked.Exchange( ref db._aheadBytes, 0 );
			stop.Dispose();
		}
	}
}
