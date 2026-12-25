using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Dxbc;
using Frostbite.Levels;

namespace FrostbiteMounts;

/// <summary>
/// What a level draws over its terrain's ground, as a model resource: each decal by its own shader. The game draws the flat
/// ones into the ground's textures, and the near ones, which add what's only seen close up, over that. Its rivers and lakes
/// are among them.
/// </summary>
sealed class FrostbiteTerrainDecalLoader( string levelName ) : ResourceLoader<FrostbiteGameMount>
{
	public static string NameOf( string levelName ) => levelName + "_terrain_decals";

	/// <summary>Neighbouring decals of one shader. One with a reach, in metres, is drawn only that close to the camera.</summary>
	internal sealed record Part( string Shader, bool Water, float Reach, Vertex[] Vertices, int[] Indices, BBox Bounds );

	internal struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 TexCoord;
		// How deep water is here, in metres.
		[VertexLayout.TexCoord( 1 )] public Vector2 Depth;
		// Beyond 0 to 1 in places.
		[VertexLayout.Color] public Vector4 Mask;
	}

	/// <summary>
	/// The decals of a terrain, in the order they're drawn over one another, laid on its ground as it's drawn. None where the
	/// game's aren't read. Touches nothing of the engine's, so it can run on any thread.
	/// </summary>
	internal static List<Part> Geometry( Frostbite.AssetDatabase db, string terrain, IReadOnlyList<TerrainPatch> patches )
	{
		if ( db.Formats.TerrainDecals?.Read( db, terrain ) is not { } decals ) return new();
		var drape = new TerrainDrape( FrostbiteTerrain.Drawn( patches ) );
		return Parts( decals.Flat.Select( drape.Lay ) ).Concat( Parts( decals.Near.Select( drape.Settle ), reach: decals.Reach ) ).Concat( Parts( decals.Water, drape ) ).ToList();
	}

	// The decals drape is given for are water, over its ground.
	static IEnumerable<Part> Parts( IEnumerable<TerrainDecal> decals, TerrainDrape water = null, float reach = 0 )
	{
		string shader = null;
		var vertices = new List<Vertex>();
		var indices = new List<int>();
		foreach ( var drawn in decals )
		{
			float[] depths = null;
			var decal = water?.Fill( drawn, out depths ) ?? drawn;
			if ( decal.Indices.Length == 0 ) continue;
			if ( decal.Shader != shader && indices.Count > 0 ) yield return Take();
			shader = decal.Shader;
			int first = vertices.Count;
			for ( int i = 0; i < decal.Vertices.Length; i++ )
			{
				var v = decal.Vertices[i];
				vertices.Add( new Vertex
				{
					Position = FrostbiteModelLoader.ConvertPosition( v.Position ),
					Normal = FrostbiteModelLoader.ConvertDirection( v.Normal ),
					Tangent = new Vector4( FrostbiteModelLoader.ConvertDirection( v.Tangent ), 1 ),
					TexCoord = v.Uv,
					Depth = new Vector2( depths?[i] ?? 0, 0 ),
					Mask = v.Mask,
				} );
			}
			foreach ( int index in decal.Indices ) indices.Add( first + index );
		}
		if ( indices.Count > 0 ) yield return Take();

		Part Take()
		{
			var part = new Part( shader, water is not null, reach, vertices.ToArray(), indices.ToArray(), BBox.FromPoints( vertices.Select( v => v.Position ) ) );
			vertices.Clear();
			indices.Clear();
			return part;
		}
	}

	protected override object Load() => LiveResources.Get( Path, Read );

	Model Read()
	{
		var db = Host.Database;
		if ( db is null ) return Model.Error;
		try
		{
			if ( FrostbiteTerrainLoader.TerrainOf( Host, levelName ) is not { } terrain ) return Model.Error;
			db.Formats.Materials.LoadShaders( db, levelName );
			return Build( FrostbiteTerrainLoader.TakeDecals( Host.Ident, levelName ) ?? Geometry( db, terrain, TerrainReader.Read( db, terrain ) ) ) ?? Model.Error;
		}
		catch ( Exception e )
		{
			Log.Warning( $"{Host.Title} {levelName}: terrain decals failed: {e.Message}" );
			return Model.Error;
		}
	}

	// Its meshes are drawn in their order.
	Model Build( List<Part> parts )
	{
		var builder = Model.Builder.WithName( NameOf( levelName ) );
		var materials = new Dictionary<(string Shader, bool Water, float Reach), Material>();
		int drawn = 0;
		foreach ( var part in parts )
		{
			var key = (part.Shader, part.Water, part.Reach);
			if ( !materials.TryGetValue( key, out var material ) ) materials[key] = material = Material( part );
			if ( material is null ) continue;
			var mesh = new Mesh( material ) { Bounds = part.Bounds };
			mesh.CreateVertexBuffer( part.Vertices.Length, part.Vertices.AsSpan() );
			mesh.CreateIndexBuffer( part.Indices.Length, part.Indices.AsSpan() );
			builder.AddMesh( mesh );
			drawn++;
		}
		return drawn == 0 ? null : FrostbiteMaterials.Anchor( builder.Create(), materials.Values.Where( m => m is not null ).ToArray() );
	}

	// Drawn by its own shader once that's compiled, and nothing until then; null where its level's shaders don't have it.
	Material Material( Part part )
	{
		var host = Host;
		var sources = host.Database.Formats.Materials;
		if ( (part.Water ? sources.WaterPass( host.Database, part.Shader ) : sources.DecalPass( host.Database, part.Shader )) is not { } pass )
		{
			Log.Trace( $"{host.Title} {levelName}: no shader for the terrain's {part.Shader}" );
			return null;
		}
		var shader = part.Water ? FrostbiteMaterials.GroundWaterShaderPath : FrostbiteMaterials.GroundDecalShaderPath;
		var material = FrostbiteMaterials.New( $"{NameOf( levelName )}_{part.Shader[(part.Shader.LastIndexOf( '/' ) + 1)..]}", shader );
		if ( part.Water ) material.SetFeature( "F_TRANSLUCENT", 1 );
		else material.Set( "g_flReach", part.Reach );
		FrostbiteShaderPrograms.Add( host.Ident, material, shader, () => ((host.Ident, levelName, part.Shader), () =>
		{
			var made = GBufferProgram.Translate( pass, t => FrostbiteMaterials.TextureInfo( host, t ), null, null, out var why );
			Log.Trace( $"{host.Title}: program of terrain decal {part.Shader}: {why}" );
			return made;
		}) );
		return material;
	}
}
