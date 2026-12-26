using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;
using Frostbite.Fb2013;
using Frostbite.Resources;

namespace Frostbite.Fb2014;

/// <summary>
/// The 2014 shapes of objects. An object's bodies are its physics component's, and what shots hit is a shape of the body things bump into
/// rather than a body of its own. The shapes are those of Havok 2013's newer physics, each with its part and material.
/// </summary>
public sealed class Fb2014CollisionReader : CollisionReader
{
	// A body that stands in for another, with the shapes of that.
	const int Proxy = 5;

	// Where an image has its sections' headers, and how long each is.
	const int SectionsAt = 80, SectionSize = 64;

	protected override CollisionRole[] RolesOf( EbxObject entity )
	{
		if ( Deref( entity["PhysicsData"] ) is not { } physics ) return base.RolesOf( entity );
		var components = entity.GetArray( "Components" ).Select( Deref ).Where( c => c is not null );
		var bodies = physics.GetArray( "RigidBodies" ).Concat( components.SelectMany( c => c.GetArray( "PhysicsBodies" ) ) ).Select( Deref ).Where( b => b is not null ).ToList();
		var roles = bodies.Select( b => Convert.ToInt32( b["RigidBodyType"] ?? 0 ) ).Where( r => r != Proxy ).Select( r => (CollisionRole)r ).ToList();
		// What shots hit is after the bodies' own, where it isn't the same.
		if ( bodies.Any( b => Convert.ToInt32( b["RaycastRootShapeIndex"] ?? 0 ) == roles.Count ) ) roles.Add( CollisionRole.Raycast );
		return roles.ToArray();
	}

	private protected override Walk WalkOf( byte[] data, byte[] meta ) =>
		HavokImage.Read( data, meta, SectionsAt, SectionSize ) is { } image ? new ShapeWalk( image, data ) : null;

	sealed class ShapeWalk( HavokImage image, byte[] data ) : Walk( image, data )
	{
		// In every shape: its skin, and its part with the material's number above it. A convex one's points are from where it says how many there are.
		const int RadiusAt = 20, UserAt = 24, PointsAt = 48;

		// In a capsule, its ends; in a group, what it's of; in a mesh, its packed triangles, which are after what every object starts with.
		const int EndsAt = 80, MembersAt = 96, MemberSize = 128, MeshAt = 96, Tree = 16;

		protected override void Visit( int at, Matrix place, int firstPart, int depth )
		{
			if ( at < 0 || depth > MostNested ) return;
			int part = (int)(Image.UInt( at + UserAt ) & 0xFFFF);
			float radius = Image.Float( at + RadiusAt );
			switch ( Image.ClassOf( at ) )
			{
				case "hknpStaticCompoundShape":
				{
					var (first, count) = Image.List( at + MembersAt );
					for ( int i = first; i < first + count * MemberSize; i += MemberSize ) Visit( Image.Pointer( i + 80 ), Placement( i ) * place, firstPart, depth + 1 );
					break;
				}
				case "hknpConvexPolytopeShape" or "hknpTriangleShape":
					Add( CollisionForm.Hull, Points( at ), place, radius, part );
					break;
				case "hknpCapsuleShape":
					Add( CollisionForm.Capsule, new[] { Image.Vector( at + EndsAt ), Image.Vector( at + EndsAt + 16 ) }, place, radius, part );
					break;
				case "hknpSphereShape":
					Add( CollisionForm.Capsule, Points( at ).Take( 1 ), place, radius, part );
					break;
				case "hknpCompressedMeshShape":
				{
					// A run is of the material alone: a mesh is all of one part.
					int tree = Image.Pointer( at + MeshAt ) + Tree, runs = Image.List( tree + RunsAt ).At;
					AddMesh( tree, place, radius, part, r => (Image.Byte( runs + r * 4 + 2 ), Image.Byte( runs + r * 4 + 3 ), (uint)Image.UShort( runs + r * 4 ) << 16) );
					break;
				}
			}
		}

		IEnumerable<Vector3> Points( int at )
		{
			int first = at + PointsAt + Image.UShort( at + PointsAt + 2 );
			return Enumerable.Range( 0, Image.UShort( at + PointsAt ) ).Select( i => Image.Vector( first + i * 16 ) );
		}

		// Where a group has a member: its axes, its place and its scale, sixteen bytes each.
		Matrix Placement( int at )
		{
			Vector3 x = Image.Vector( at ), y = Image.Vector( at + 16 ), z = Image.Vector( at + 32 ), to = Image.Vector( at + 48 );
			return Matrix.CreateScale( Image.Vector( at + 64 ) ) * new Matrix( x.x, x.y, x.z, 0, y.x, y.y, y.z, 0, z.x, z.y, z.z, 0, to.x, to.y, to.z, 1 );
		}
	}
}
