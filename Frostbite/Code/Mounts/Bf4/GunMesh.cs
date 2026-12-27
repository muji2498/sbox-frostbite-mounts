using System;
using Frostbite;
using FbPose = Frostbite.Ant.BonePose;

namespace FrostbiteMounts.Bf4;

/// <summary>
/// Puts MeshSets together into one model.
/// </summary>
static class GunMesh
{
	// Adds a MeshSet's drawable sections. map turns the mesh's bone indices into model bones (-1: nearest); null builds it unskinned.
	public static void Add( FrostbiteGameMount host, AssetDatabase db, ModelBuilder builder, string path, string meshName,
		Func<int, int> map, int rigidBone, FbPose? place, Func<Vector3, int> nearest = null, List<Vector3> hull = null, Func<int, FbPose?> bake = null,
		Func<string, bool> sections = null, Func<string, Material> material = null, Vector3? scale = null )
	{
		if ( !db.Res.TryGetValue( meshName, out var res ) ) return;
		var meshSet = db.ReadMeshSet( res );
		if ( meshSet.Lods.Count == 0 ) return;
		var lod = meshSet.Lods[0];
		var buffer = db.GetLodBuffer( lod );
		if ( buffer is null ) return;

		var materials = new FrostbiteMaterials( host, db, meshName );
		var shortName = meshName[(meshName.LastIndexOf( '/' ) + 1)..];

		for ( int s = 0; s < lod.Sections.Count; s++ )
		{
			var section = lod.Sections[s];
			if ( string.IsNullOrEmpty( section.MaterialName ) || section.PrimitiveCount == 0 || section.VertexCount == 0 || !section.IsTriangles )
				continue;
			if ( sections is not null && !sections( section.MaterialName ) ) continue;
			// Shadow caster proxies and sights' aimed-in occluders are never drawn.
			if ( section.MaterialName.EndsWith( "shadow", StringComparison.OrdinalIgnoreCase ) ) continue;

			var d = db.DecodeSection( buffer, lod, section );
			int count = d.Positions.Length;
			bool skinned = map is not null && d.BoneIndices is not null && d.BoneWeights is not null;
			var vertices = new FrostbiteModelLoader.ModelVertex[count];
			var mins = new Vector3( float.MaxValue );
			var maxs = new Vector3( float.MinValue );

			for ( int i = 0; i < count; i++ )
			{
				var fbPos = d.Positions[i];
				var fbNormal = d.Normals is null ? new Vector3( 0, 1, 0 ) : d.Normals[i];
				var t = d.Tangents is null ? new Vector4( 1, 0, 0, 1 ) : d.Tangents[i];
				var fbTangent = new Vector3( t.x, t.y, t.z );
				if ( place is { } at && d.BoneIndices is null )
				{
					if ( scale is { } factor ) fbPos *= factor;
					fbPos = at.Apply( fbPos );
					fbNormal = at.Rotation * fbNormal;
					fbTangent = at.Rotation * fbTangent;
				}
				else if ( bake is not null && d.BoneIndices is not null && d.BoneWeights is not null )
				{
					// Unskinned output: pose the vertex once, blending each bone's bind-to-pose move by weight.
					var pos = Vector3.Zero; var nrm = Vector3.Zero; var tan = Vector3.Zero; float total = 0;
					for ( int k = 0; k < 4; k++ )
					{
						float w = d.BoneWeights[i * 4 + k] / 255f;
						if ( w <= 0 ) continue;
						int bone = d.BoneIndices[i * 4 + k];
						var move = (bone & 0x8000) != 0 ? null : bake( bone );
						if ( move is not { } m ) { pos += fbPos * w; nrm += fbNormal * w; tan += fbTangent * w; }
						else
						{
							pos += m.Apply( fbPos ) * w;
							nrm += m.Rotation * fbNormal * w;
							tan += m.Rotation * fbTangent * w;
						}
						total += w;
					}
					if ( total > 0 ) { fbPos = pos / total; fbNormal = nrm; fbTangent = tan; }
				}

				var p = FrostbiteModelLoader.ConvertPosition( fbPos );
				mins = Vector3.Min( mins, p );
				maxs = Vector3.Max( maxs, p );

				vertices[i] = new FrostbiteModelLoader.ModelVertex
				{
					Position = p,
					Normal = FrostbiteModelLoader.ConvertDirection( fbNormal ).Normal,
					Tangent = new Vector4( FrostbiteModelLoader.ConvertDirection( fbTangent ).Normal, t.w ),
					TexCoord = d.TexCoords0 is null ? Vector2.Zero : new Vector2( d.TexCoords0[i].x, d.TexCoords0[i].y ),
					Color = Color32.White,
					BlendIndices = new Color32( (byte)Math.Clamp( rigidBone, 0, 255 ), 0, 0, 0 ),
					BlendWeights = new Color32( 255, 0, 0, 0 ),
				};

				if ( !skinned ) continue;

				int o = i * 4;
				int near = -1;
				byte B( int k )
				{
					int bone = d.BoneIndices[o + k];
					int mapped = (bone & 0x8000) != 0 ? -1 : map( bone );
					if ( mapped < 0 || mapped > 255 )
					{
						if ( near < 0 ) near = nearest?.Invoke( d.Positions[i] ) ?? Math.Max( rigidBone, 0 );
						mapped = near;
					}
					return (byte)mapped;
				}
				vertices[i].BlendIndices = new Color32( B( 0 ), B( 1 ), B( 2 ), B( 3 ) );
				vertices[i].BlendWeights = new Color32( d.BoneWeights[o], d.BoneWeights[o + 1], d.BoneWeights[o + 2], d.BoneWeights[o + 3] );
			}

			var name = $"{path}/{shortName}_{section.MaterialName}_{s}";
			var mesh = new Mesh( material?.Invoke( name ) ?? materials.Create( name, section, s ) ) { Bounds = new BBox( mins, maxs ) };
			mesh.CreateVertexBuffer( count, vertices.AsSpan() );
			mesh.CreateIndexBuffer( d.Indices.Length, d.Indices.AsSpan() );
			builder.AddMesh( mesh );
			builder.AddTraceMesh( vertices, d.Indices );

			if ( hull is not null )
				for ( int i = 0, step = Math.Max( 1, count / 256 ); i < count; i += step ) hull.Add( vertices[i].Position );
		}
	}

	public static Vector3 Muzzle( AssetDatabase db, string receiver, IEnumerable<Bf4WeaponInfo.Part> parts, Func<Bf4WeaponInfo.Part, string> partMesh )
	{
		float maxX = float.MinValue;
		var tips = new List<Vector3>();
		void Scan( string meshName, FbPose? place )
		{
			if ( meshName is null || !db.Res.TryGetValue( meshName, out var res ) ) return;
			var meshSet = db.ReadMeshSet( res );
			if ( meshSet.Lods.Count == 0 ) return;
			var lod = meshSet.Lods[0];
			var buffer = db.GetLodBuffer( lod );
			if ( buffer is null ) return;
			foreach ( var section in lod.Sections )
			{
				if ( string.IsNullOrEmpty( section.MaterialName ) || section.VertexCount == 0 ) continue;
				foreach ( var fb in db.DecodeSection( buffer, lod, section ).Positions )
				{
					var v = FrostbiteModelLoader.ConvertPosition( place is { } at ? at.Apply( fb ) : fb );
					if ( v.x > maxX + 0.5f ) { maxX = v.x; tips.Clear(); }
					if ( v.x >= maxX - 0.5f ) tips.Add( v );
				}
			}
		}

		Scan( receiver, null );
		foreach ( var part in parts )
			Scan( partMesh( part ), part.Skinned ? null : part.Offset );

		if ( tips.Count == 0 ) return Vector3.Forward * 20;
		var sum = Vector3.Zero;
		foreach ( var t in tips ) sum += t;
		return sum / tips.Count;
	}
}
