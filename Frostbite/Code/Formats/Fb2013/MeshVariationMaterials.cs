using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Frostbite.Dxbc;
using Frostbite.Ebx;
using Frostbite.Resources;

namespace Frostbite.Fb2013;

/// <summary>
/// Fb2013 materials from mesh variation databases, shader databases and texture names.
/// </summary>
public sealed class MeshVariationMaterials : IMaterialSource
{
	sealed class Cache
	{
		public readonly ConcurrentDictionary<(uint Graph, string Parameters), MaterialRecipe> Recipes = new();
		public readonly ConcurrentDictionary<uint, MaterialRecipe> Emissions = new();
	}

	static readonly ConditionalWeakTable<AssetDatabase, Cache> Caches = new();

	public IMeshMaterials Open( AssetDatabase db, string meshName, bool isWeapon, Action<string> log, uint variation = 0, Vector3? ground = null ) => new Mesh( db, meshName, isWeapon, variation, ground );
	public bool ReadsShaderGraphs => true;
	public void LoadShaders( AssetDatabase db, string level ) => LevelShaderDatabases.Of( db ).LoadLevel( level );
	public void LoadShadersOf( AssetDatabase db, string meshName ) => LevelShaderDatabases.Of( db ).LoadLevelOf( meshName );
	public IEnumerable<string> ShaderTextures( AssetDatabase db, string shader ) => LevelShaderDatabases.Of( db ).ShaderTextures( shader, withShared: true );
	public SurfacePass TerrainPass( AssetDatabase db, string shader, bool near ) => LevelShaderDatabases.Of( db ).TerrainPass( shader, near );
	public SurfacePass DecalPass( AssetDatabase db, string shader ) => LevelShaderDatabases.Of( db ).DecalPass( shader );
	public SurfacePass WaterPass( AssetDatabase db, string shader ) => LevelShaderDatabases.Of( db ).WaterPass( shader );
	public SurfacePass ScatterPass( AssetDatabase db, string shader ) => LevelShaderDatabases.Of( db ).TerrainPass( shader, true ) ?? LevelShaderDatabases.Of( db ).TerrainPass( shader, false );
	public EbxObject DrawnMaterial( AssetDatabase db, string meshName, int materialId, uint variation = 0 ) => MeshVariationIndex.DrawnMaterial( db, meshName, materialId, variation );

	public bool Redraws( AssetDatabase db, string levelFolder, string meshName, uint variation )
	{
		if ( variation == 0 ) return false;
		MeshVariationIndex.Of( db ).ReadVariations( levelFolder );
		return MeshVariationIndex.Of( db ).Redraws( meshName, variation );
	}

	public bool ShowsMovie( AssetDatabase db, string meshName, uint variation ) => MeshVariationIndex.Of( db ).ShowsMovie( meshName, variation );

	public Vector3? VariationGlow( AssetDatabase db, string levelFolder, string meshName, uint variation )
	{
		if ( variation == 0 ) return null;
		var shaders = LevelShaderDatabases.Of( db );
		for ( int id = 0; MeshVariationIndex.MeshMaterial( db, meshName, id ).Material is not null; id++ )
		{
			if ( shaders.GraphEmission( meshName, id ) is not { Pass.ShowsMovie: false } found ) continue;
			var own = MeshVariationIndex.Of( db ).VariationVectors( levelFolder, meshName, id, variation );
			if ( own.Count == 0 ) continue;
			var vectors = MeshVariationIndex.MaterialVectors( db, meshName, id );
			var material = ShaderRecipe.EmissionAt( found.Pass, vectors );
			foreach ( var (name, value) in own ) vectors[name] = value;
			// One that only changes the material's other parameters leaves its glow alone.
			if ( ShaderRecipe.EmissionAt( found.Pass, vectors ) is { } varied && material is { } before && (varied - before).Length > 1e-3f ) return varied;
		}
		return null;
	}

	public DrivenGlow DrivenGlow( AssetDatabase db, string levelFolder, string meshName, uint variation, IEnumerable<string> valueNames )
	{
		var shaders = LevelShaderDatabases.Of( db );
		for ( int id = 0; MeshVariationIndex.MeshMaterial( db, meshName, id ).Material is not null; id++ )
		{
			if ( shaders.GraphEmission( meshName, id ) is not { Pass.ShowsMovie: false } found ) continue;
			var vectors = MeshVariationIndex.MaterialVectors( db, meshName, id );
			foreach ( var (name, value) in MeshVariationIndex.Of( db ).VariationVectors( levelFolder, meshName, id, variation ) ) vectors[name] = value;
			var driven = valueNames.Where( vectors.ContainsKey ).Distinct().ToList();
			if ( driven.Count == 0 ) return null;
			foreach ( var name in driven ) vectors[name] = default;
			if ( ShaderRecipe.EmissionAt( found.Pass, vectors ) is not { } baseline ) return null;
			var deltas = new Dictionary<string, (Vector3 X, Vector3 Y, Vector3 Z)>( StringComparer.Ordinal );
			foreach ( var name in driven )
			{
				Vector3 Unit( Vector4 unit )
				{
					vectors[name] = unit;
					var lit = ShaderRecipe.EmissionAt( found.Pass, vectors ) ?? baseline;
					vectors[name] = default;
					return new Vector3( lit.x - baseline.x, lit.y - baseline.y, lit.z - baseline.z );
				}
				deltas[name] = (Unit( new Vector4( 1, 0, 0, 0 ) ), Unit( new Vector4( 0, 1, 0, 0 ) ), Unit( new Vector4( 0, 0, 1, 0 ) ));
			}
			return new DrivenGlow( baseline, deltas );
		}
		return null;
	}

	public Dictionary<uint, string> ShaderValueNames( AssetDatabase db, string meshName ) =>
		LevelShaderDatabases.Of( db ).GraphVectors( meshName, 0 ).Keys.ToDictionary( ShaderDatabase.Hash, n => n );

	public string ShaderValueMask( AssetDatabase db, string meshName ) =>
		LevelShaderDatabases.Of( db ).GraphTextures( meshName, 0 ).FirstOrDefault();

	public Dictionary<int, string> VariationDiffuses( AssetDatabase db, string levelFolder, IReadOnlyDictionary<long, int> wanted )
	{
		var result = new Dictionary<int, string>();
		if ( wanted.Count == 0 ) return result;
		var remaining = new Dictionary<long, int>( wanted );
		foreach ( var name in db.Ebx.Keys.Where( k => k.StartsWith( levelFolder, StringComparison.OrdinalIgnoreCase ) && MeshVariationIndex.IsDatabase( k ) ).ToList() )
		{
			if ( remaining.Count == 0 ) break;
			foreach ( var entry in db.GetPartition( name )?.Root?.GetArray( "Entries" ).Select( EbxObject.From ) ?? Enumerable.Empty<EbxObject>() )
			{
				if ( entry is null || !remaining.TryGetValue( Convert.ToInt64( entry["VariationAssetNameHash"] ?? 0 ) & 0xffffffff, out int look ) ) continue;
				foreach ( var p in entry.GetArray( "Materials" ).Select( EbxObject.From ).SelectMany( m => m?.GetArray( "TextureParameters" ).Select( EbxObject.From ) ?? Enumerable.Empty<EbxObject>() ) )
					if ( p?["ParameterName"] as string == "Diffuse" && p["Value"] is EbxPointer { External: { } texture } && db.ResolveFileGuid( texture.FileGuid, "levels/", "" ) is { } textureName )
					{
						result[look] = textureName;
						remaining.Remove( Convert.ToInt64( entry["VariationAssetNameHash"] ) & 0xffffffff );
						break;
					}
			}
		}
		return result;
	}

	static MaterialRecipe ToMaterialRecipe( ShaderRecipe recipe ) => recipe is null ? null
		: new MaterialRecipe( recipe.Scale, recipe.Taps.Select( t => new MaterialRecipeTap( t.Texture, t.Source, t.U, t.V, t.Channel, t.Mean, t.MeanRgb, t.Weight, t.Linear ) ).ToList() );

	sealed class Mesh( AssetDatabase db, string meshName, bool isWeapon, uint variation, Vector3? ground ) : IMeshMaterials
	{
		// The section's main pass, on the ground the mesh stands on, and what that is where it shows.
		(uint Graph, SurfacePass Pass, string Ground)? Main( MeshSetSection section )
		{
			if ( LevelShaderDatabases.Of( db ).GraphPass( meshName, section.MaterialId, variation ) is not { } found ) return null;
			return ground is { } color && found.Pass.ReadsGround ? (found.Graph, found.Pass.ReadBy( Fb2013GBuffer.ReadOn( color ) ), $"{color}") : (found.Graph, found.Pass, "");
		}

		public bool Shows( MeshSetSection section ) => Main( section ) is not { Pass.Unseen: true };

		public bool ListsSectionTextures => false;
		public bool ReadsShaderGraphs => !isWeapon;

		public Dictionary<string, string> Named( MeshSetSection section )
		{
			// An expansion's guns mostly use their own expansion's textures.
			var expansion = db.Conventions.Expansion( meshName );
			var index = MeshVariationIndex.Of( db );
			if ( isWeapon ) return index.Textures( meshName, section.MaterialId, "win32/weapons/", WeaponTextureRoots( expansion ) );
			var textures = index.Textures( meshName, section.MaterialId, "levels/", "" );
			index.VariationTextures( meshName, section.MaterialId, variation, textures );
			return textures;
		}

		string[] WeaponTextureRoots( string expansion )
		{
			var roots = db.Conventions.WeaponRoots;
			return expansion.Length == 0 ? roots : roots.Concat( roots.Select( root => expansion + root ) ).ToArray();
		}

		// The mesh material's own VectorParameters, over its shader graph's defaults.
		public Dictionary<string, Vector4> Vectors( MeshSetSection section )
		{
			if ( !isWeapon ) return MeshVariationIndex.MaterialVectors( db, meshName, section.MaterialId, variation );
			var result = new Dictionary<string, Vector4>( StringComparer.OrdinalIgnoreCase );
			MeshVariationIndex.ShaderVectors( MeshVariationIndex.MeshMaterial( db, meshName, section.MaterialId ).Material, result );
			return result;
		}

		public MaterialRecipe Recipe( MeshSetSection section, Func<string, SurfaceTexture> textures, Action<string> log )
		{
			if ( Main( section ) is not { } found ) return null;
			var vectors = Vectors( section );
			var key = (found.Graph, found.Ground + string.Join( ";", vectors.OrderBy( v => v.Key, StringComparer.OrdinalIgnoreCase ).Select( v => $"{v.Key}={v.Value}" ) ));
			return Caches.GetOrCreateValue( db ).Recipes.GetOrAdd( key, _ =>
			{
				var made = ShaderRecipe.Probe( found.Pass, textures, vectors, out var why );
				log?.Invoke( $"recipe of {meshName} #{section.MaterialId}: {why}{(made is null ? "" : " " + made)}" );
				return ToMaterialRecipe( made );
			} );
		}

		public (MaterialRecipe Recipe, Vector3 Scale)? Emission( MeshSetSection section, Func<string, SurfaceTexture> textures, Action<string> log )
		{
			if ( LevelShaderDatabases.Of( db ).GraphEmission( meshName, section.MaterialId, variation ) is not { } found ) return null;
			// A movie's picture is only there once its program runs.
			if ( found.Pass.ShowsMovie ) return null;
			// Its texture read is the graph's, whatever the colour: probed with the graph's own parameters, which light it.
			var glow = Caches.GetOrCreateValue( db ).Emissions.GetOrAdd( found.Graph, _ =>
			{
				var made = ShaderRecipe.ProbeEmission( found.Pass, textures, null, out var why );
				log?.Invoke( $"glow of {meshName} #{section.MaterialId}: {why}{(made is null ? "" : " " + made)}" );
				return ToMaterialRecipe( made );
			} );
			if ( glow is null ) return null;
			var scale = ShaderRecipe.EmissionAt( found.Pass, Vectors( section ) ) ?? glow.Scale;
			return (glow, scale);
		}

		public SurfaceShader Shader( MeshSetSection section, int sectionIndex, bool decal )
		{
			if ( isWeapon ) return null;
			var drawn = Main( section );
			if ( decal ) drawn = drawn is null && LevelShaderDatabases.Of( db ).GraphDecal( meshName, section.MaterialId, variation ) is { } over ? (over.Graph, over.Pass, "") : null;
			if ( drawn is not { } found ) return null;
			return new SurfaceShader( () =>
			{
				var vectors = Vectors( section );
				var own = Named( section );
				// A preset graph samples each mesh's own maps: they're part of what it is.
				var key = string.Join( ";", vectors.OrderBy( v => v.Key, StringComparer.OrdinalIgnoreCase ).Select( v => $"{v.Key}={v.Value}" )
					.Concat( own.OrderBy( v => v.Key, StringComparer.OrdinalIgnoreCase ).Select( v => $"{v.Key}={v.Value}" ) ) );
				return new SurfaceShader.Source( $"{found.Graph:x8} {found.Ground}{key}", new[] { found.Pass }, vectors, own );
			} );
		}

		public List<string> Candidates( MeshSetSection section, int sectionIndex, out bool compiled )
		{
			var fromShader = isWeapon ? null : LevelShaderDatabases.Of( db ).GraphTextures( meshName, section.MaterialId, variation );
			compiled = fromShader is { Count: > 0 };
			var list = new List<string>();
			list.AddRange( compiled ? fromShader : db.TexturesNear( meshName ) );
			return list;
		}
	}
}
