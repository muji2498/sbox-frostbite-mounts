using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Dxbc;
using Frostbite.Ebx;

namespace Frostbite.Fb2013;

/// <summary>
/// A level's compiled shader databases.
/// </summary>
public sealed class LevelShaderDatabases
{
	readonly AssetDatabase _db;
	readonly Dictionary<string, ShaderDatabase> _databases = new( StringComparer.OrdinalIgnoreCase );
	readonly object _lock = new();
	// Each is read once, and only whoever needs it waits for that.
	readonly ConcurrentDictionary<string, Lazy<bool>> _reads = new( StringComparer.OrdinalIgnoreCase );

	LevelShaderDatabases( AssetDatabase db ) => _db = db;

	public static LevelShaderDatabases Of( AssetDatabase db ) => db.Extension( d => new LevelShaderDatabases( d ) );

	public bool LoadLevel( string level ) => Load( $"{level}/shaderdb" );

	public bool Load( string resName ) => _reads.GetOrAdd( resName, name => new Lazy<bool>( () => Read( name ) ) ).Value;

	bool Read( string resName )
	{
		if ( !_db.Res.TryGetValue( resName, out var res ) ) return false;
		try
		{
			var watch = System.Diagnostics.Stopwatch.StartNew();
			var database = ShaderDatabase.Read( _db.GetResData( res ) );
			_db.Log?.Invoke( $"Read {resName}: {database.Textures.Count} shader graphs, {database.Shared.Count} shared overlays ({watch.ElapsedMilliseconds} ms)" );
			lock ( _lock ) _databases[resName] = database;
			return true;
		}
		catch ( Exception e )
		{
			_db.Log?.Invoke( $"Couldn't read {resName}: {e.Message}" );
			return false;
		}
	}

	// The textures a material's shader graph samples: lowercase asset names, main pass first, without the level's shared overlays.
	public List<string> GraphTextures( string meshName, int materialId, uint variation = 0 )
	{
		var graph = GraphName( meshName, materialId, variation );
		return graph is null ? new() : Find( graph, withShared: false );
	}

	public Dictionary<string, Vector4> GraphVectors( string meshName, int materialId, uint variation = 0 )
	{
		var result = new Dictionary<string, Vector4>( StringComparer.OrdinalIgnoreCase );
		if ( GraphName( meshName, materialId, variation ) is not { } graph ) return result;
		uint hash = ShaderDatabase.Hash( graph );
		lock ( _lock )
		{
			foreach ( var database in _databases.Values )
				if ( database.Vectors.TryGetValue( hash, out var vectors ) && vectors.Count > 0 )
				{
					foreach ( var (name, value) in vectors ) result[name] = value;
					break;
				}
		}
		return result;
	}

	public (uint Graph, SurfacePass Pass)? GraphPass( string meshName, int materialId, uint variation = 0 )
	{
		if ( GraphName( meshName, materialId, variation ) is not { } graph ) return null;
		uint hash = ShaderDatabase.Hash( graph );
		lock ( _lock )
		{
			foreach ( var database in _databases.Values )
				if ( database.Passes.TryGetValue( hash, out var pass ) ) return (hash, pass);
		}
		return null;
	}

	// What the graph's passes are (ShaderDatabase.Kinds); null when the level's shaders don't have it.
	public (string Graph, HashSet<string> Kinds)? GraphKinds( string meshName, int materialId, uint variation = 0 )
	{
		if ( GraphName( meshName, materialId, variation ) is not { } graph ) return null;
		uint hash = ShaderDatabase.Hash( graph );
		lock ( _lock )
		{
			foreach ( var database in _databases.Values )
				if ( database.Kinds.TryGetValue( hash, out var kinds ) ) return (graph, kinds);
		}
		return (graph, null);
	}

	// The pass that adds the material's glow, if its graph has one.
	public (uint Graph, SurfacePass Pass)? GraphEmission( string meshName, int materialId, uint variation = 0 )
	{
		if ( GraphName( meshName, materialId, variation ) is not { } graph ) return null;
		uint hash = ShaderDatabase.Hash( graph );
		lock ( _lock )
		{
			foreach ( var database in _databases.Values )
				if ( database.Emissions.TryGetValue( hash, out var pass ) ) return (hash, pass);
		}
		return null;
	}

	// The pass that blends the material into the G-buffer, or over the lit scene, if its graph has no main pass.
	public (uint Graph, SurfacePass Pass)? GraphDecal( string meshName, int materialId, uint variation = 0 )
	{
		if ( GraphName( meshName, materialId, variation ) is not { } graph ) return null;
		uint hash = ShaderDatabase.Hash( graph );
		lock ( _lock )
		{
			foreach ( var database in _databases.Values )
				if ( database.Decals.TryGetValue( hash, out var pass ) || database.Veils.TryGetValue( hash, out pass ) ) return (hash, pass);
		}
		return null;
	}

	// The pass that draws a terrain's decal, by its shader's name.
	public SurfacePass DecalPass( string shaderName )
	{
		uint hash = ShaderDatabase.Hash( shaderName );
		lock ( _lock )
		{
			foreach ( var database in _databases.Values )
				if ( database.Passes.TryGetValue( hash, out var pass ) || database.Decals.TryGetValue( hash, out pass )
					|| database.Veils.TryGetValue( hash, out pass ) || database.Grounds.TryGetValue( hash, out pass ) ) return pass;
		}
		return null;
	}

	// The pass that draws a terrain's water, by its shader's name: one like any surface's, or one that lights it itself.
	public SurfacePass WaterPass( string shaderName )
	{
		uint hash = ShaderDatabase.Hash( shaderName );
		lock ( _lock )
		{
			foreach ( var database in _databases.Values )
			{
				if ( !database.Passes.TryGetValue( hash, out var pass ) && !database.Veils.TryGetValue( hash, out pass ) ) continue;
				var water = pass.ReadBy( Fb2013GBuffer.ReadWater );
				// What it adds to its colour is what it mirrors.
				water.Glow = null;
				foreach ( var (register, _, name) in pass.Read().Textures )
					if ( Fb2013GBuffer.AroundWater.ContainsKey( name ) ) water.Textures.TryAdd( register, name );
				return water;
			}
		}
		return null;
	}

	// The pass that draws a set of a terrain's layers: into what its ground is drawn from, or over that close to the camera.
	public SurfacePass TerrainPass( string shaderName, bool near )
	{
		uint hash = ShaderDatabase.Hash( shaderName );
		lock ( _lock )
		{
			foreach ( var database in _databases.Values )
				if ( (near ? database.Passes : database.Grounds).TryGetValue( hash, out var pass ) ) return pass;
		}
		return null;
	}

	string[] _levels;

	// The level whose folder a mesh is in, if any.
	string LevelOf( string meshName )
	{
		_levels ??= Frostbite.Levels.LevelReader.AllLevels( _db ).ToArray();
		foreach ( var level in _levels )
			if ( meshName.StartsWith( level.AsSpan( 0, level.LastIndexOf( '/' ) + 1 ), StringComparison.OrdinalIgnoreCase ) ) return level;
		return null;
	}

	public bool LoadLevelOf( string meshName ) => LevelOf( meshName ) is { } level && LoadLevel( level );

	internal string GraphName( string meshName, int materialId, uint variation = 0 )
	{
		LoadLevelOf( meshName );

		var material = MeshVariationIndex.DrawnMaterial( _db, meshName, materialId, variation );
		if ( material?["Shader"] is not EbxObject shader || shader["Shader"] is not EbxPointer { External: { } external } ) return null;
		return _db.ResolveFileGuid( external.FileGuid, "" );
	}

	public List<string> ShaderTextures( string shaderName, bool withShared = false ) => Find( shaderName, withShared );

	List<string> Find( string shaderName, bool withShared )
	{
		var result = new List<string>();
		uint hash = ShaderDatabase.Hash( shaderName );
		lock ( _lock )
		{
			foreach ( var database in _databases.Values )
			{
				if ( !database.Textures.TryGetValue( hash, out var textures ) ) continue;
				foreach ( var texture in textures )
					if ( (withShared || !database.Shared.Contains( texture )) && !result.Contains( texture ) && _db.Res.ContainsKey( texture ) ) result.Add( texture );
				if ( result.Count > 0 ) break;
			}
		}
		return result;
	}
}
