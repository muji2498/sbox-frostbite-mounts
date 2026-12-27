using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
using Frostbite.Resources;

namespace FrostbiteMounts;

sealed partial class FrostbiteModelLoader
{
	/// <summary>
	/// Builds a single skinned model from several Frostbite meshes sharing one skeleton, with optional embedded ANT animations.
	/// </summary>
	internal static Model BuildAssembled(
		FrostbiteGameMount mount,
		string modelPath,
		IReadOnlyList<string> meshNames,
		Skeleton skeleton,
		IReadOnlyList<(string Name, AntClip Clip, bool Looping)> animations = null )
	{
		var db = mount?.Database;
		if ( db is null || skeleton is null || meshNames is null || meshNames.Count == 0 ) return Model.Error;

		var conventions = db.Conventions ?? GameConventions.Default;
		var builder = Model.Builder.WithName( modelPath );
		AddBones( builder, skeleton );
		var skinBone = SkinBoneRemap( skeleton );

		var collisionPoints = new List<Vector3>();
		bool hasMeshes = false;
		using var materialScope = FrostbiteMaterials.BuildScope();

		foreach ( var meshName in meshNames )
		{
			if ( !db.Res.TryGetValue( meshName, out var res ) ) continue;
			var meshSet = db.ReadMeshSet( res );
			if ( meshSet.Lods.Count == 0 ) continue;
			var lod = meshSet.Lods[0];
			var buffer = lod.ChunkId != Guid.Empty ? db.GetChunkData( lod.ChunkId ) : lod.InlineData;
			if ( buffer is null ) continue;

			var materials = new FrostbiteMaterials( mount, db, meshName, 0 );
			var graphs = !GameConventions.Under( meshName, conventions.NoShaderGraphRoots ) ? GlassShaders.GraphsOf( db, meshName, 0 ) : Array.Empty<string>();
			var sections = new List<(int Index, MeshSetSection Section, DecodedSection Decoded)>();

			for ( int s = 0; s < lod.Sections.Count; s++ )
			{
				var section = lod.Sections[s];
				if ( string.IsNullOrEmpty( section.MaterialName ) || section.PrimitiveCount == 0 || section.VertexCount == 0 || !section.IsTriangles )
					continue;
				var decoded = db.DecodeSection( buffer, lod, section );
				if ( decoded is not null ) sections.Add( (s, section, decoded) );
			}
			if ( sections.Count == 0 ) continue;

			var fit = new SkeletonFit( lod, sections.Select( x => x.Decoded ).ToList() );
			var holders = fit.Holders( skeleton, ProceduralBones.Drivers( db, meshName, skeleton.BoneCount ) );

			foreach ( var (s, section, decoded) in sections )
			{
				int count = decoded.Positions.Length;
				var vertices = new ModelVertex[count];
				var mins = new Vector3( float.MaxValue );
				var maxs = new Vector3( float.MinValue );
				bool skinned = decoded.BoneIndices is not null && decoded.BoneWeights is not null;

				for ( int i = 0; i < count; i++ )
				{
					var p = ConvertPosition( decoded.Positions[i] );
					mins = Vector3.Min( mins, p );
					maxs = Vector3.Max( maxs, p );

					var n = decoded.Normals is null ? Vector3.Up : ConvertDirection( decoded.Normals[i] );
					var tan = decoded.Tangents is null ? new Vector4( 1, 0, 0, 1 ) : decoded.Tangents[i];
					var tangent = ConvertDirection( new Vector3( tan.x, tan.y, tan.z ) );

					vertices[i] = new ModelVertex
					{
						Position = p,
						Normal = n.Normal,
						Tangent = new Vector4( tangent.Normal, tan.w ),
						TexCoord = decoded.TexCoords0 is null ? Vector2.Zero : new Vector2( decoded.TexCoords0[i].x, decoded.TexCoords0[i].y ),
						TexCoord2 = (decoded.TexCoords1 ?? decoded.TexCoords0) is { } uv2 ? new Vector2( uv2[i].x, uv2[i].y ) : Vector2.Zero,
						LightmapUv = decoded.LightmapUvs is { } own ? own[i] : Vector2.Zero,
						Color = VertexColor( decoded.Colors, i ),
						BlendWeights = new Color32( 255, 0, 0, 0 ),
					};

					if ( skinned )
					{
						int o = i * 4;
						byte B( int k )
						{
							int bone = decoded.BoneIndices[o + k];
							if ( (bone & DecodedSection.ProceduralBone) != 0 ) bone = holders.GetValueOrDefault( bone & ~DecodedSection.ProceduralBone );
							return (byte)skinBone[bone < skeleton.BoneCount ? bone : 0];
						}
						vertices[i].BlendIndices = new Color32( B( 0 ), B( 1 ), B( 2 ), B( 3 ) );
						vertices[i].BlendWeights = new Color32(
							decoded.BoneWeights[o], decoded.BoneWeights[o + 1], decoded.BoneWeights[o + 2], decoded.BoneWeights[o + 3] );
					}
				}

				var bounds = new BBox( mins, maxs );
				var glass = GlassShaders.Of( conventions.ShaderWords, graphs, section.MaterialId );
				bool clear = glass == GlassShaders.Kind.Pane;
				var material = materials.Create( $"{modelPath}/{meshName[(meshName.LastIndexOf( '/' ) + 1)..]}_{section.MaterialName}_{s}", section, s, clear, false );
				if ( material is not null && CutoutShaders.Of( conventions.ShaderWords, graphs, section.MaterialId ) && material.GetTexture( "g_tColor" ) is not null )
				{
					material.Set( "g_flAlphaTest", 1f );
					material.Set( "g_flSmoothnessInAlpha", 0f );
				}

				var mesh = new Mesh( material ) { Bounds = bounds };
				mesh.CreateVertexBuffer( count, vertices.AsSpan() );
				mesh.CreateIndexBuffer( decoded.Indices.Length, decoded.Indices.AsSpan() );
				builder.AddMesh( mesh );
				builder.AddTraceMesh( vertices, decoded.Indices );
				hasMeshes = true;

				int step = Math.Max( 1, count / 128 );
				for ( int i = 0; i < count; i += step )
					collisionPoints.Add( vertices[i].Position );
			}
		}

		if ( !hasMeshes ) return Model.Error;

		if ( collisionPoints.Count >= 4 )
			builder.AddCollisionHull( collisionPoints.ToArray() );

		if ( animations is { Count: > 0 } )
		{
			var rig = new AntRig( skeleton );
			foreach ( var (name, clip, looping) in animations )
			{
				if ( clip is null ) continue;
				AddEmbeddedClip( builder, skeleton, rig, clip, name, looping );
			}
		}

		return builder.Create();
	}

	static void AddEmbeddedClip( ModelBuilder builder, Skeleton skeleton, AntRig rig, AntClip clip, string name, bool looping )
	{
		var anim = builder.AddAnimation( name, clip.Fps ).WithLooping( looping );
		int count = Math.Max( clip.FrameCount, 2 );
		int bones = skeleton.BoneCount;
		for ( int f = 0; f < count; f++ )
		{
			var local = rig.BindLocal.ToArray();
			rig.ApplyLocal( clip, Math.Min( f, clip.FrameCount - 1 ), local );
			for ( int b = 0; b < Math.Min( 3, bones ); b++ )
				if ( skeleton.BoneNames[b] is "Reference" or "AITrajectory" or "Trajectory" )
					local[b].Position = rig.BindLocal[b].Position;

			var model = rig.ToModel( local );
			var world = new Transform[bones];
			for ( int b = 0; b < bones; b++ )
			{
				var t = model[b].ToTransform();
				world[b] = new Transform( ConvertPosition( t.Translation ), ConvertRotation( t ) );
			}
			var frame = new List<Transform>( bones );
			for ( int b = 0; b < bones; b++ )
			{
				int p = skeleton.Parents[b];
				frame.Add( p >= 0 ? world[p].ToLocal( world[b] ) : world[b] );
			}
			anim.AddFrame( frame );
		}
	}
}
