using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Fb2013;

/// <summary>
/// The mesh variation databases of an Fb2013 game, indexed.
/// </summary>
public sealed class MeshVariationIndex
{
	readonly AssetDatabase _db;
	readonly Dictionary<(Guid Mesh, Guid Material), Dictionary<string, Guid>> _variations = new();
	readonly HashSet<string> _indexed = new( StringComparer.OrdinalIgnoreCase );
	readonly object _lock = new();

	MeshVariationIndex( AssetDatabase db ) => _db = db;

	public static MeshVariationIndex Of( AssetDatabase db ) => db.Extension( d => new MeshVariationIndex( d ) );

	// Named for what they are, as reading every asset for its type would take too long.
	internal static bool IsDatabase( string name ) => name.Contains( "meshvariationdb", StringComparison.OrdinalIgnoreCase );

	// A material's textures by shader parameter name, from the default variation.
	public Dictionary<string, string> Textures( string meshName, int materialId, string databases, params string[] texturePrefixes )
	{
		var result = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		Dictionary<string, Guid> parameters;
		lock ( _lock )
		{
			if ( _indexed.Add( databases ) && !LoadCache( databases ) )
			{
				var watch = System.Diagnostics.Stopwatch.StartNew();
				int before = _variations.Count;
				var added = new List<((Guid, Guid) Key, Dictionary<string, Guid> Parameters)>();
				// Under the folder, or the same folder under an expansion's root.
				var under = _db.Ebx.Values.Where( e => IsDatabase( e.Name ) &&
					(e.Name.StartsWith( databases, StringComparison.OrdinalIgnoreCase ) || e.Name.Contains( "/" + databases, StringComparison.OrdinalIgnoreCase )) ).ToList();
				var data = _db.ReadEach( under, _db.GetEbxData );
				foreach ( var e in under )
				{
					try { Index( new EbxReader( data[e] ).ReadPartition(), _variations, added ); }
					catch { }
				}
				_db.Log?.Invoke( $"Indexed {_variations.Count - before} mesh variation materials under {databases} in {watch.ElapsedMilliseconds} ms" );
				SaveCache( databases, added );
			}

			var (mesh, material) = MeshMaterial( _db, meshName, materialId );
			if ( material is null || !_variations.TryGetValue( (mesh.FileGuid, material.InstanceGuid), out parameters ) ) return result;
		}
		Resolve( parameters, result, texturePrefixes );
		return result;
	}

	// What the databases of the bundles meshes are in say, for what comes with no level.
	readonly Dictionary<(Guid Mesh, Guid Material), Dictionary<string, Guid>> _bundled = new();
	readonly HashSet<string> _bundlesRead = new( StringComparer.OrdinalIgnoreCase );
	ILookup<string, EbxAssetInfo> _databases;

	/// <summary>
	/// A material's textures by shader parameter name: from the database in the mesh's own bundle, where the game gives what
	/// comes with no level one to itself, else from the levels'.
	/// </summary>
	public Dictionary<string, string> Textures( string meshName, int materialId )
	{
		if ( Bundled( meshName, materialId ) is not { } parameters ) return Textures( meshName, materialId, "levels/", "" );
		var result = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		Resolve( parameters, result, "" );
		return result;
	}

	Dictionary<string, Guid> Bundled( string meshName, int materialId )
	{
		if ( _db.Conventions.SharedShaderBundles.Length == 0 || _db.BundleOf( meshName ) is not { } bundle || bundle.StartsWith( "levels/", StringComparison.OrdinalIgnoreCase ) ) return null;
		lock ( _lock )
		{
			_databases ??= _db.Ebx.Values.Where( e => IsDatabase( e.Name ) ).ToLookup( e => _db.BundleOf( e.Name ), StringComparer.OrdinalIgnoreCase );
			if ( _bundlesRead.Add( bundle ) )
				foreach ( var e in _databases[bundle] )
				{
					try { Index( new EbxReader( _db.GetEbxData( e ) ).ReadPartition(), _bundled ); }
					catch { }
				}
			var (mesh, material) = MeshMaterial( _db, meshName, materialId );
			return material is null ? null : _bundled.GetValueOrDefault( (mesh.FileGuid, material.InstanceGuid) );
		}
	}

	void Resolve( Dictionary<string, Guid> parameters, Dictionary<string, string> into, params string[] texturePrefixes )
	{
		foreach ( var (name, texture) in parameters )
			if ( _db.ResolveFileGuid( texture, texturePrefixes ) is { } textureName ) into[name] = textureName;
	}

	// What an object variation draws a mesh's material with: its own shader, where it names one, its vectors and textures.
	sealed record MaterialVariation( EbxObject Material, bool OwnShader, Dictionary<string, Vector4> Vectors, Dictionary<string, Guid> Textures );

	readonly Dictionary<(Guid Mesh, uint Variation, Guid Material), MaterialVariation> _materialVariations = new();
	readonly HashSet<string> _variationsIndexed = new( StringComparer.OrdinalIgnoreCase );

	// The shader vector parameters an object variation gives a mesh's material, from the mesh variation databases
	// under a level's folder; empty when it changes none.
	public Dictionary<string, Vector4> VariationVectors( string levelFolder, string meshName, int materialId, uint variation )
	{
		if ( variation != 0 ) ReadVariations( levelFolder );
		return VariationOf( meshName, materialId, variation )?.Vectors ?? new( StringComparer.OrdinalIgnoreCase );
	}

	/// <summary>
	/// Reads the object variations in the mesh variation databases under a level's folder, once.
	/// </summary>
	public void ReadVariations( string levelFolder )
	{
		lock ( _lock )
		{
			if ( _variationsIndexed.Add( levelFolder ) )
				foreach ( var e in _db.Ebx.Values )
				{
					if ( !e.Name.StartsWith( levelFolder, StringComparison.OrdinalIgnoreCase ) || !IsDatabase( e.Name ) ) continue;
					try { IndexVariations( new EbxReader( _db.GetEbxData( e ) ).ReadPartition() ); }
					catch { }
				}
		}
	}

	MaterialVariation VariationOf( string meshName, int materialId, uint variation )
	{
		if ( variation == 0 ) return null;
		lock ( _lock )
		{
			var (mesh, material) = MeshMaterial( _db, meshName, materialId );
			return mesh is not null && material is not null ? _materialVariations.GetValueOrDefault( (mesh.FileGuid, variation, material.InstanceGuid) ) : null;
		}
	}

	/// <summary>
	/// The textures an object variation gives a mesh's material by shader parameter name, over those it has.
	/// </summary>
	public void VariationTextures( string meshName, int materialId, uint variation, Dictionary<string, string> into )
	{
		if ( VariationOf( meshName, materialId, variation ) is not { } varied ) return;
		if ( varied.OwnShader ) into.Clear();
		Resolve( varied.Textures, into, "" );
	}

	/// <summary>
	/// Whether an object variation of those read draws any of a mesh's materials with another shader, or places the
	/// level's movie on it its own way.
	/// </summary>
	public bool Redraws( string meshName, uint variation )
	{
		if ( variation == 0 ) return false;
		var shaders = LevelShaderDatabases.Of( _db );
		for ( int id = 0; MeshMaterial( _db, meshName, id ).Material is not null; id++ )
		{
			if ( VariationOf( meshName, id, variation ) is not { } varied ) continue;
			if ( varied.OwnShader && shaders.ShaderName( meshName, id, variation ) != shaders.ShaderName( meshName, id ) ) return true;
			if ( varied.Vectors.Count > 0 && shaders.GraphEmission( meshName, id, variation ) is { Pass.ShowsMovie: true } ) return true;
		}
		return false;
	}

	/// <summary>
	/// Whether any of a mesh's materials, as an object variation draws them, shows the level's movie.
	/// </summary>
	public bool ShowsMovie( string meshName, uint variation )
	{
		var shaders = LevelShaderDatabases.Of( _db );
		for ( int id = 0; MeshMaterial( _db, meshName, id ).Material is not null; id++ )
			if ( shaders.GraphEmission( meshName, id, variation ) is { Pass.ShowsMovie: true } ) return true;
		return false;
	}

	void IndexVariations( EbxPartition part )
	{
		foreach ( var e in (part.Root?.GetArray( "Entries" ) ?? new()).Select( EbxObject.From ) )
		{
			uint variation = unchecked((uint)Convert.ToInt64( e?["VariationAssetNameHash"] ?? 0 ));
			if ( variation == 0 || e["Mesh"] is not EbxPointer { External: { } mesh } ) continue;
			foreach ( var m in e.GetArray( "Materials" ).Select( EbxObject.From ) )
			{
				if ( m?["Material"] is not EbxPointer { External: { } material } ) continue;
				var owner = m["MaterialVariation"] switch
				{
					EbxPointer { Internal: { } inner } => inner,
					EbxPointer { External: { } x } when _db.ResolveFileGuid( x.FileGuid, "" ) is { } name => _db.GetPartition( name )?.Objects.FirstOrDefault( o => o.InstanceGuid == x.ClassGuid ),
					_ => null,
				};
				if ( owner is null ) continue;
				var vectors = new Dictionary<string, Vector4>( StringComparer.OrdinalIgnoreCase );
				ShaderVectors( owner, vectors );
				bool ownShader = (owner["Shader"] as EbxObject)?["Shader"] is EbxPointer { External: not null };
				var textures = TextureParameters( m );
				if ( ownShader || vectors.Count > 0 || textures.Count > 0 )
					_materialVariations.TryAdd( (mesh.FileGuid, variation, material.ClassGuid), new( owner, ownShader, vectors, textures ) );
			}
		}
	}

	// A material's (or material variation's) shader VectorParameters, over what's in the dictionary.
	public static void ShaderVectors( EbxObject owner, Dictionary<string, Vector4> into ) => ParameterVectors( owner?["Shader"] as EbxObject, into );

	internal static void ParameterVectors( EbxObject shader, Dictionary<string, Vector4> into )
	{
		if ( shader is null ) return;
		foreach ( var p in shader.GetArray( "VectorParameters" ).Select( EbxObject.From ) )
			if ( p?["ParameterName"] is string name && p["Value"] is EbxObject v )
				into[name] = new( Convert.ToSingle( v["x"] ?? 0f ), Convert.ToSingle( v["y"] ?? 0f ), Convert.ToSingle( v["z"] ?? 0f ), Convert.ToSingle( v["w"] ?? 0f ) );
		// What it switches on or off.
		foreach ( var p in shader.GetArray( "BoolParameters" ).Select( EbxObject.From ) )
			if ( p?["ParameterName"] is string name && p["Value"] is bool on )
				into[name] = new( on ? 1 : 0, 0, 0, 0 );
	}

	// A placed mesh material's shader vectors: its own VectorParameters over its shader graph's defaults, with an object
	// variation's over those.
	public static Dictionary<string, Vector4> MaterialVectors( AssetDatabase db, string meshName, int materialId, uint variation = 0 )
	{
		var result = LevelShaderDatabases.Of( db ).GraphVectors( meshName, materialId, variation );
		var varied = Of( db ).VariationOf( meshName, materialId, variation );
		if ( varied is not { OwnShader: true } ) ShaderVectors( MeshMaterial( db, meshName, materialId ).Material, result );
		if ( varied is not null ) foreach ( var (name, value) in varied.Vectors ) result[name] = value;
		return result;
	}

	/// <summary>
	/// What names the shader a mesh's material is drawn with: the material, or the object variation's that replaces it.
	/// </summary>
	internal static EbxObject DrawnMaterial( AssetDatabase db, string meshName, int materialId, uint variation ) =>
		Of( db ).VariationOf( meshName, materialId, variation ) is { OwnShader: true } varied ? varied.Material : MeshMaterial( db, meshName, materialId ).Material;

	internal static (EbxPartition Mesh, EbxObject Material) MeshMaterial( AssetDatabase db, string meshName, int materialId )
	{
		var mesh = db.Ebx.ContainsKey( meshName ) ? db.GetPartition( meshName ) : null;
		var material = mesh?.Root?.GetArray( "Materials" ) is { } list && materialId >= 0 && materialId < list.Count ? EbxObject.From( list[materialId] ) : null;
		return (mesh, material);
	}

	static void Index( EbxPartition part, Dictionary<(Guid, Guid), Dictionary<string, Guid>> into, List<((Guid, Guid) Key, Dictionary<string, Guid> Parameters)> added = null )
	{
		foreach ( var entry in part.Root?.GetArray( "Entries" ) ?? new() )
		{
			var e = EbxObject.From( entry );
			if ( e is null || Convert.ToInt64( e["VariationAssetNameHash"] ?? 0 ) != 0 || e["Mesh"] is not EbxPointer { External: { } mesh } ) continue;
			foreach ( var m in e.GetArray( "Materials" ).Select( EbxObject.From ) )
			{
				if ( m?["Material"] is not EbxPointer { External: { } material } ) continue;
				var key = (mesh.FileGuid, material.ClassGuid);
				if ( into.ContainsKey( key ) ) continue;
				var parameters = TextureParameters( m );
				if ( parameters.Count > 0 ) { into[key] = parameters; added?.Add( (key, parameters) ); }
			}
		}
	}

	static Dictionary<string, Guid> TextureParameters( EbxObject material )
	{
		var parameters = new Dictionary<string, Guid>( StringComparer.OrdinalIgnoreCase );
		foreach ( var p in material.GetArray( "TextureParameters" ).Select( EbxObject.From ) )
			if ( p?["ParameterName"] is string name && p["Value"] is EbxPointer { External: { } texture } )
				parameters[name] = texture.FileGuid;
		return parameters;
	}

	string CacheKey( string databases ) => _db.CacheKey( $"frostbite-meshvariations-{databases.Replace( '/', '_' )}" );

	bool LoadCache( string databases )
	{
		if ( _db.LoadCache is null ) return false;
		try
		{
			var watch = System.Diagnostics.Stopwatch.StartNew();
			if ( _db.LoadCache( CacheKey( databases ) ) is not { Length: > 4 } data ) return false;
			var r = new System.IO.BinaryReader( new System.IO.MemoryStream( data ) );
			int count = r.ReadInt32();
			var entries = new List<((Guid, Guid), Dictionary<string, Guid>)>( count );
			for ( int i = 0; i < count; i++ )
			{
				var key = (new Guid( r.ReadBytes( 16 ) ), new Guid( r.ReadBytes( 16 ) ));
				int n = r.ReadInt32();
				var parameters = new Dictionary<string, Guid>( n, StringComparer.OrdinalIgnoreCase );
				for ( int k = 0; k < n; k++ ) parameters[r.ReadString()] = new Guid( r.ReadBytes( 16 ) );
				entries.Add( (key, parameters) );
			}
			foreach ( var (key, parameters) in entries ) _variations.TryAdd( key, parameters );
			_db.Log?.Invoke( $"Loaded {count} mesh variation materials under {databases} from the cache in {watch.ElapsedMilliseconds} ms" );
			return true;
		}
		catch ( Exception e )
		{
			_db.Log?.Invoke( $"Couldn't read the mesh variation cache: {e.Message}" );
			return false;
		}
	}

	void SaveCache( string databases, List<((Guid, Guid) Key, Dictionary<string, Guid> Parameters)> entries )
	{
		if ( _db.SaveCache is null ) return;
		try
		{
			var stream = new System.IO.MemoryStream();
			var w = new System.IO.BinaryWriter( stream );
			w.Write( entries.Count );
			foreach ( var ((mesh, material), parameters) in entries )
			{
				w.Write( mesh.ToByteArray() ); w.Write( material.ToByteArray() );
				w.Write( parameters.Count );
				foreach ( var (name, texture) in parameters ) { w.Write( name ); w.Write( texture.ToByteArray() ); }
			}
			_db.SaveCache( CacheKey( databases ), stream.ToArray() );
		}
		catch ( Exception e ) { _db.Log?.Invoke( $"Couldn't save the mesh variation cache: {e.Message}" ); }
	}
}
