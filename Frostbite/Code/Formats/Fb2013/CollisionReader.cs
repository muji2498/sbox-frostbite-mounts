using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;
using Frostbite.Resources;

namespace Frostbite.Fb2013;

/// <summary>
/// What an object collides as: the bodies its blueprint lists and what each is for, and the shapes of them from its Havok resource, a
/// tree for each body down to boxes, hulls, balls, capsules, cylinders and packed meshes. Shapes that several places share are given for each.
/// </summary>
/// <remarks>Adapted from Rime's ShapeReader and HavokPhysicsData.</remarks>
public class CollisionReader : ICollisionReader
{
	// The resource's own header: arrays with a byte for each part that says which of the materials it's made of, and the materials.
	const int PartMaterialsAt = 28, MaterialsAt = 40;

	// A cylinder's hull has this many sides.
	const int CylinderSides = 12;

	protected const int MostNested = 32;

	static readonly ObjectCollision Nothing = new( Array.Empty<CollisionBody>() );

	// The roles of the bodies each object has, by its mesh: none for one that's passed through, null where its blueprint doesn't say.
	sealed class Known : System.Collections.Concurrent.ConcurrentDictionary<string, CollisionRole[]>;

	public bool IsPassedThrough( AssetDatabase db, string mesh ) => Roles( db, mesh ) is { Length: 0 };

	public ObjectCollision Read( AssetDatabase db, string mesh )
	{
		if ( Roles( db, mesh ) is not { } roles ) return null;
		if ( roles.Length == 0 ) return Nothing;
		var bodies = db.Res.TryGetValue( $"{StemOf( mesh )}_physics_win32", out var res ) ? WalkOf( db.GetResData( res ), res.ResMeta )?.Read() : null;
		return bodies is null ? null : new ObjectCollision( bodies.Zip( roles, ( shapes, role ) => new CollisionBody( role, shapes ) ).ToList() );
	}

	// The shapes of a physics resource; null where it has no objects.
	private protected virtual Walk WalkOf( byte[] data, byte[] meta ) => HavokImage.Read( data, meta ) is { } image ? new Walk( image, data ) : null;

	/// <summary>What each body an object collides as is for, in the order its resource has them: none for one that's passed through, null where it doesn't say.</summary>
	protected virtual CollisionRole[] RolesOf( EbxObject entity )
	{
		if ( Deref( entity["PhysicsData"] ) is { } physics )
			return physics.GetArray( "RigidBodies" ).Select( Deref ).Select( b => (CollisionRole)Convert.ToInt32( b?["RigidBodyType"] ?? 0 ) ).ToArray();
		// Objects of other kinds have what they collide as elsewhere.
		return entity.Type == "StaticModelEntityData" ? Array.Empty<CollisionRole>() : null;
	}

	// A blueprint "{x}" draws the mesh "{x}_mesh" and collides as "{x}_physics_win32".
	static string StemOf( string mesh ) => mesh[..^"_mesh".Length];

	CollisionRole[] Roles( AssetDatabase db, string mesh ) => db.Extension( _ => new Known() ).GetOrAdd( mesh, _ =>
	{
		if ( !mesh.EndsWith( "_mesh", StringComparison.OrdinalIgnoreCase ) || !db.Ebx.ContainsKey( StemOf( mesh ) ) ) return null;
		try
		{
			return db.GetPartition( StemOf( mesh ) )?.Root is { Type: "ObjectBlueprint" } root && Deref( root["Object"] ) is { } entity ? RolesOf( entity ) : null;
		}
		catch { return null; }
	} );

	protected static EbxObject Deref( object value ) => value switch
	{
		EbxObject o => o,
		EbxPointer { Internal: { } i } => i,
		_ => null,
	};

	private protected class Walk( HavokImage image, byte[] data )
	{
		protected HavokImage Image => image;

		readonly uint[] _materials = Enumerable.Range( 0, BitConverter.ToInt32( data, MaterialsAt ) )
			.Select( i => BitConverter.ToUInt32( data, BitConverter.ToInt32( data, MaterialsAt + 4 ) + i * sizeof( uint ) ) ).ToArray();
		List<CollisionShape> _shapes;

		public IReadOnlyList<IReadOnlyList<CollisionShape>> Read()
		{
			var bodies = new List<IReadOnlyList<CollisionShape>>();
			foreach ( int container in image.Objects.Where( o => image.ClassOf( o ) == "HavokPhysicsContainer" ) )
			{
				var (at, count) = image.List( container + 8 );
				for ( int i = 0; i < count; i++ )
				{
					_shapes = new();
					Visit( image.Pointer( at + i * sizeof( int ) ), Matrix.Identity, 0, 0 );
					bodies.Add( _shapes );
				}
			}
			return bodies;
		}

		// The material of a part's shapes that aren't meshes.
		uint MaterialOf( int part )
		{
			int count = BitConverter.ToInt32( data, PartMaterialsAt ), at = BitConverter.ToInt32( data, PartMaterialsAt + 4 );
			return part >= 0 && part < count && data[at + part] < _materials.Length ? _materials[data[at + part]] : 0;
		}

		protected virtual void Visit( int at, Matrix place, int firstPart, int depth )
		{
			if ( at < 0 || depth > MostNested ) return;
			int part = firstPart + (int)(image.UInt( at + 12 ) & 0xFFFF);
			switch ( image.ClassOf( at ) )
			{
				case "hkpListShape" or "hkpMoppBvTreeShape":
					foreach ( int child in image.PointedBy( at ) ) Visit( child, place, firstPart, depth + 1 );
					break;
				case "hkpConvexTranslateShape":
					Visit( image.Pointer( at + 24 ), Matrix.CreateTranslation( image.Vector( at + 32 ) ) * place, firstPart, depth + 1 );
					break;
				case "hkpConvexTransformShape":
					Visit( image.Pointer( at + 24 ), Placement( at + 32 ) * place, firstPart, depth + 1 );
					break;
				case "hkpStaticCompoundShape":
				{
					var (first, count) = image.List( at + 32 );
					for ( int i = first; i < first + count * 64; i += 64 )
					{
						// One that stands for a member of a group has how many parts that has in its top byte, and which is the first below.
						uint user = image.UInt( i + 60 );
						Visit( image.Pointer( i + 48 ), Placement( i ) * place, user >> 24 != 0 ? (int)(user & 0xFFFFFF) : firstPart, depth + 1 );
					}
					break;
				}
				case "hkpBoxShape":
				{
					var half = image.Vector( at + 32 );
					var corners = Enumerable.Range( 0, 8 ).Select( i => new Vector3( (i & 1) != 0 ? half.x : -half.x, (i & 2) != 0 ? half.y : -half.y, (i & 4) != 0 ? half.z : -half.z ) );
					Add( CollisionForm.Hull, corners, place, image.Float( at + 16 ), part );
					break;
				}
				case "hkpConvexVerticesShape":
				{
					// Points in fours: the x of each, then the y, then the z.
					int blocks = image.List( at + 64 ).At, count = image.Int( at + 76 );
					var points = Enumerable.Range( 0, count ).Select( i => blocks + i / 4 * 48 + i % 4 * 4 )
						.Select( p => new Vector3( image.Float( p ), image.Float( p + 16 ), image.Float( p + 32 ) ) );
					Add( CollisionForm.Hull, points, place, image.Float( at + 16 ), part );
					break;
				}
				case "hkpCylinderShape":
				{
					Vector3 from = image.Vector( at + 32 ), to = image.Vector( at + 48 ), along = (to - from).Normal;
					var side = Vector3.Cross( along, MathF.Abs( along.y ) < 0.9f ? Vector3.Up : Vector3.Forward ).Normal;
					var other = Vector3.Cross( along, side );
					float radius = image.Float( at + 20 );
					var rim = Enumerable.Range( 0, CylinderSides ).Select( i => i * MathF.Tau / CylinderSides ).Select( a => (side * MathF.Cos( a ) + other * MathF.Sin( a )) * radius );
					Add( CollisionForm.Hull, rim.SelectMany( r => new[] { from + r, to + r } ), place, image.Float( at + 16 ), part );
					break;
				}
				case "hkpCapsuleShape":
					Add( CollisionForm.Capsule, new[] { image.Vector( at + 32 ), image.Vector( at + 48 ) }, place, image.Float( at + 16 ), part );
					break;
				case "hkpSphereShape":
					Add( CollisionForm.Capsule, new[] { Vector3.Zero }, place, image.Float( at + 16 ), part );
					break;
				case "hkpBvCompressedMeshShape":
				{
					var (palette, count) = image.List( at + PaletteAt );
					int runs = image.List( at + Tree + RunsAt ).At;
					AddMesh( at + Tree, place, image.Float( at + 16 ), firstPart, r => (image.Byte( runs + r * 8 + 4 ), image.Byte( runs + r * 8 + 5 ),
						image.Byte( runs + r * 8 + 1 ) is var user && user < count ? image.UInt( palette + user * 4 ) : 0) );
					break;
				}
			}
		}

		// A translation, a rotation and a scale, sixteen bytes each.
		Matrix Placement( int at ) => Matrix.CreateScale( image.Vector( at + 32 ) )
			* Matrix.CreateRotation( new Rotation( image.Float( at + 16 ), image.Float( at + 20 ), image.Float( at + 24 ), image.Float( at + 28 ) ) )
			* Matrix.CreateTranslation( image.Vector( at ) );

		protected void Add( CollisionForm form, IEnumerable<Vector3> points, Matrix place, float radius, int part )
		{
			if ( form == CollisionForm.Hull )
			{
				points = Grown( points.ToArray(), radius );
				radius = 0;
			}
			_shapes.Add( new CollisionShape( form, points.Select( p => place.Transform( p ) ).ToArray(), null, radius, part, new[] { MaterialOf( part ) } ) );
		}

		// A hull has a skin around its points, which is what touches things.
		static IEnumerable<Vector3> Grown( Vector3[] points, float by )
		{
			if ( by <= 0 || points.Length == 0 ) return points;
			var low = points.Aggregate( ( a, b ) => Vector3.Min( a, b ) );
			var high = points.Aggregate( ( a, b ) => Vector3.Max( a, b ) );
			Vector3 centre = (low + high) / 2, half = (high - low) / 2;
			var scale = new Vector3( Scale( half.x ), Scale( half.y ), Scale( half.z ) );
			var grown = points.Select( p => centre + (p - centre) * scale );
			// One with no thickness has its skin on both sides.
			var skin = new Vector3( half.x > Flat ? 0 : by, half.y > Flat ? 0 : by, half.z > Flat ? 0 : by );
			return skin == Vector3.Zero ? grown : grown.SelectMany( p => new[] { p - skin, p + skin } );

			float Scale( float side ) => side > Flat ? (side + by) / side : 1;
		}

		const float Flat = 0.0001f;

		// Where things are in a packed mesh, from its tree on: the box it's all in, its sections, their primitives, and their vertices, their
		// own or shared among them. A section has its own box, what its vertices are packed by, and which of each of the others it has.
		const int Tree = 80, PaletteAt = 44;

		protected const int RunsAt = 120;

		// The runs say how many primitives are of which part and material: the first, how many, and the material's number above the part's.
		protected void AddMesh( int tree, Matrix place, float radius, int firstPart, Func<int, (int First, int Count, uint User)> runOf )
		{
			var (sections, sectionCount) = image.List( tree + 60 );
			int primitives = image.List( tree + 72 ).At, sharedIndex = image.List( tree + 84 ).At, own = image.List( tree + 96 ).At, shared = image.List( tree + 108 ).At;
			Vector3 low = image.Vector( tree + 16 ), high = image.Vector( tree + 32 );
			var sharedScale = (high - low) / new Vector3( (1 << 21) - 1, (1 << 21) - 1, (1 << 22) - 1 );

			var made = new Dictionary<int, Mesh>();
			for ( int s = sections; s < sections + sectionCount * 96; s += 96 )
			{
				Vector3 origin = image.Vector( s + 48 ), scale = image.Vector( s + 60 );
				int firstOwn = image.Int( s + 72 ), firstShared = image.Int( s + 76 ) >> 8, prims = image.Int( s + 80 ), sectionRuns = image.Int( s + 84 );
				int ownCount = image.Byte( s + 88 ), sharedCount = image.Byte( s + 89 ), primCount = prims & 0xFF;
				var points = new Vector3[ownCount + sharedCount];
				for ( int i = 0; i < ownCount; i++ )
				{
					uint v = image.UInt( own + (firstOwn + i) * 4 );
					points[i] = place.Transform( origin + new Vector3( v & 0x7FF, v >> 11 & 0x7FF, v >> 22 ) * scale );
				}
				for ( int i = 0; i < sharedCount; i++ )
				{
					ulong v = image.ULong( shared + image.UShort( sharedIndex + (firstShared + i) * 2 ) * 8 );
					points[ownCount + i] = place.Transform( low + new Vector3( v & 0x1FFFFF, v >> 21 & 0x1FFFFF, v >> 42 ) * sharedScale );
				}

				// Which part and material each primitive is of, in runs of them.
				var users = new uint[primCount];
				for ( int run = sectionRuns >> 8, last = run + (sectionRuns & 0xFF); run < last; run++ )
				{
					var (first, count, user) = runOf( run );
					users.AsSpan( first, Math.Min( count, primCount - first ) ).Fill( user );
				}

				for ( int i = 0; i < primCount; i++ )
				{
					int p = primitives + ((prims >> 8) + i) * 4;
					int a = image.Byte( p ), b = image.Byte( p + 1 ), c = image.Byte( p + 2 ), d = image.Byte( p + 3 );
					// One that's unused has numbers past any it could have, and a triangle its last twice.
					if ( a >= points.Length || b >= points.Length || c >= points.Length || d >= points.Length ) continue;
					int part = firstPart + (int)(users[i] & 0xFFFF);
					uint slot = users[i] >> 16, material = slot < _materials.Length ? _materials[slot] : 0;
					if ( !made.TryGetValue( part, out var mesh ) ) made[part] = mesh = new Mesh();
					mesh.Add( points[a], points[b], points[c], material );
					if ( c != d ) mesh.Add( points[a], points[c], points[d], material );
				}
			}
			foreach ( var (part, mesh) in made )
				_shapes.Add( new CollisionShape( CollisionForm.Mesh, mesh.Points.ToArray(), mesh.Indices.ToArray(), radius, part, mesh.Materials.ToArray() ) );
		}

	}

	// A part's triangles, those that meet sharing their points.
	sealed class Mesh
	{
		public readonly List<Vector3> Points = new();
		public readonly List<int> Indices = new();
		public readonly List<uint> Materials = new();
		readonly Dictionary<Vector3, int> _known = new();

		public void Add( Vector3 a, Vector3 b, Vector3 c, uint material )
		{
			Indices.Add( IndexOf( a ) );
			Indices.Add( IndexOf( b ) );
			Indices.Add( IndexOf( c ) );
			Materials.Add( material );
		}

		int IndexOf( Vector3 point )
		{
			if ( _known.TryGetValue( point, out int index ) ) return index;
			Points.Add( point );
			return _known[point] = Points.Count - 1;
		}
	}
}
