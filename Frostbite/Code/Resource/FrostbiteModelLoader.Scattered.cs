using System;
using Frostbite.Levels;
using Frostbite.Resources;

namespace FrostbiteMounts;

sealed partial class FrostbiteModelLoader
{
	/// <summary>
	/// A mesh as it's scattered over ground of a linear colour, drawn with one of the pictures in its textures and seen from as far as its
	/// reach, in metres. There's nothing to bump into. Built when a level first asks, then kept; null where there's nothing to draw.
	/// </summary>
	internal static Model Scattered( FrostbiteGameMount mount, ScatteredMesh mesh, int tile, float reach, Vector3? ground )
	{
		if ( mount.Database is null ) return null;
		var name = FormattableString.Invariant( $"scattered{mesh.Variation:x8}_{tile}of{mesh.TilesAcross}x{mesh.TilesDown}_{(mesh.FacesCamera ? "turned" : "")}{mesh.Wind}_{reach:F0}_{ground?.x:F3}_{ground?.y:F3}_{ground?.z:F3}" );
		return PartModels.GetOrAdd( (mount.Ident, mesh.Mesh, name), key =>
		{
			if ( mount.Database is not { } db || !db.Res.TryGetValue( mesh.Mesh, out var res ) ) return null;
			var loader = new FrostbiteModelLoader( mesh.Mesh ) { _mount = mount, _path = $"{mesh.Mesh}_{key.Parts}.vmdl", _variation = mesh.Variation };
			try { return loader.BuildScattered( db, res, mesh, tile, reach, ground ) is { IsError: false } model && model != Model.Error ? model : null; }
			catch ( Exception e ) { Log.Warning( $"{mount.Title}: failed to build scattered {mesh.Mesh}: {e.Message}" ); return null; }
		} );
	}

	Model BuildScattered( Frostbite.AssetDatabase db, Frostbite.ResAssetInfo res, ScatteredMesh scattered, int tile, float reach, Vector3? ground )
	{
		var meshSet = db.ReadMeshSet( res );
		var graphs = GlassShaders.GraphsOf( db, AssetName, _variation );
		using var materialScope = FrostbiteMaterials.BuildScope();
		var materials = new FrostbiteMaterials( Mount, db, AssetName, _variation, ground ) { Foliage = true, Scattered = true };
		var materialOf = new Dictionary<int, Material>();
		var builder = Model.Builder.WithName( ModelPath );
		var distances = MeshLodGroup.Of( db, AssetName ).Distances;
		// Its vertices are laid out over one picture, the first.
		var picture = new Vector2( tile % scattered.TilesAcross / (float)scattered.TilesAcross, tile / scattered.TilesAcross / (float)scattered.TilesDown );

		bool drawn = false;
		for ( int level = 0; level < Math.Min( Math.Min( meshSet.Lods.Count, distances.Length + 1 ), 8 ); level++ )
		{
			var lod = meshSet.Lods[level];
			if ( db.GetLodBuffer( lod ) is not { } buffer ) break;
			for ( int s = 0; s < lod.Sections.Count; s++ )
			{
				var section = lod.Sections[s];
				if ( string.IsNullOrEmpty( section.MaterialName ) || section.PrimitiveCount == 0 || section.VertexCount == 0 || !section.IsTriangles || !materials.Shows( section ) ) continue;
				var decoded = db.DecodeSection( buffer, lod, section );
				decoded = SheetOnSecondUv( decoded, graphs, section.MaterialId );
				var vertices = StaticVertices( decoded, out var bounds );
				for ( int i = 0; i < vertices.Length; i++ )
				{
					vertices[i].TexCoord += picture;
					if ( decoded.TexCoords1 is null ) vertices[i].TexCoord2 += picture;
				}
				// Room to turn to the camera.
				if ( scattered.FacesCamera )
				{
					float side = new[] { bounds.Mins.x, bounds.Mins.y, bounds.Maxs.x, bounds.Maxs.y }.Max( MathF.Abs );
					bounds = new BBox( new Vector3( -side, -side, bounds.Mins.z ), new Vector3( side, side, bounds.Maxs.z ) );
				}

				if ( !materialOf.TryGetValue( section.MaterialId, out var material ) )
				{
					material = CutOut( materials.Create( $"{ModelPath}/{section.MaterialName}_{s}", section, s ), graphs, section.MaterialId );
					material?.Set( "g_vScatter", new Vector4( scattered.FacesCamera ? 1 : 0, scattered.Wind, reach * Scale, 0 ) );
					materialOf[section.MaterialId] = material;
				}
				var mesh = new Mesh( material ) { Bounds = bounds };
				mesh.CreateVertexBuffer( vertices.Length, vertices.AsSpan() );
				mesh.CreateIndexBuffer( decoded.Indices.Length, decoded.Indices.AsSpan() );
				builder.AddMesh( mesh, level );
				drawn = true;
			}
			if ( level > 0 ) builder.WithLodDistance( level, distances[level - 1] * Scale );
		}
		return drawn ? materialScope.Anchor( builder.Create() ) : null;
	}
}
