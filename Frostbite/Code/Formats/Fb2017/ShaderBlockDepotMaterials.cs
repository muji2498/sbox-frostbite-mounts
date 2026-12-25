using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Dxbc;
using Frostbite.Resources;

namespace Frostbite.Fb2017;

/// <summary>
/// Fb2017 materials from a mesh's ShaderBlockDepot.
/// </summary>
public sealed class ShaderBlockDepotMaterials : IMaterialSource
{
	static ResAssetInfo DepotOf( AssetDatabase db, string meshName ) => db.Res.GetValueOrDefault( meshName + "_mesh/blocks" );

	public IEnumerable<ResAssetInfo> Reads( AssetDatabase db, string meshName )
	{
		if ( DepotOf( db, meshName ) is { } depot ) yield return depot;
	}

	// Each layer combination's shader keeps its textures in a block depot of its own.
	public Dictionary<string, int> TerrainTextures( AssetDatabase db, string terrainName )
	{
		var uses = new Dictionary<string, int>();
		var prefix = terrainName.ToLowerInvariant() + "__";
		foreach ( var (name, res) in db.Res.Where( r => r.Key.StartsWith( prefix ) && r.Key.EndsWith( "_graph/blocks" ) ) )
		{
			ShaderBlockDepot depot;
			try { depot = ShaderBlockDepot.Read( db.GetResData( res ), res.ResMeta ); }
			catch ( Exception ) { continue; }
			foreach ( var texture in depot.AllParameters.Where( p => p.IsTexture ).Select( p => db.TextureByInstanceGuid.GetValueOrDefault( p.TextureGuid ) ).Where( t => t is not null ).Distinct() )
				uses[texture] = uses.GetValueOrDefault( texture ) + 1;
		}
		return uses;
	}

	public IMeshMaterials Open( AssetDatabase db, string meshName, bool isWeapon, Action<string> log, uint variation = 0, Vector3? ground = null )
	{
		ShaderBlockDepot depot = null;
		if ( DepotOf( db, meshName ) is { } res )
		{
			try { depot = ShaderBlockDepot.Read( db.GetResData( res ), res.ResMeta ); }
			catch ( Exception e ) { log?.Invoke( $"couldn't read shader blocks for {meshName}: {e.Message}" ); }
		}
		return new Mesh( db, depot );
	}

	public void LoadShaders( AssetDatabase db, string level ) => LevelRenderDatabase.Of( db ).Load( level );

	sealed class Mesh( AssetDatabase db, ShaderBlockDepot depot ) : IMeshMaterials
	{
		public bool ListsSectionTextures => depot is not null;

		public bool ReadsGlass => true;

		public Dictionary<string, string> Named( MeshSetSection section ) => new();

		public SurfaceShader Shader( MeshSetSection section, int sectionIndex, bool decal ) => depot is null ? null : LevelRenderDatabase.Of( db ).Shader( depot, sectionIndex, section, decal );

		public List<string> Candidates( MeshSetSection section, int sectionIndex, out bool compiled )
		{
			compiled = false;
			var list = new List<string>();
			if ( depot is null ) return list;

			var guidMap = db.TextureByInstanceGuid;
			foreach ( var p in depot.GetTextureParams( 0, sectionIndex ) )
				if ( guidMap.TryGetValue( p.TextureGuid, out var textureName ) )
					list.Add( textureName );
			return list;
		}
	}
}
