using System.Collections.Generic;
using System.Linq;

namespace Frostbite.Resources;

/// <summary>What a shape fills: the hull of its points, the triangles between them, or a ball rolled from its first point to its last.</summary>
public enum CollisionForm { Hull, Mesh, Capsule }

/// <summary>What a body stands for in the game: what things bump into, what a character does, or what shots hit.</summary>
public enum CollisionRole { Collision, Detail, Character, Raycast, Group }

/// <summary>
/// A piece of what an object collides as, of one of its parts. Its materials are the game's packed ones: one, or for a mesh one for
/// each of its triangles.
/// </summary>
public sealed record CollisionShape( CollisionForm Form, Vector3[] Points, int[] Indices, float Radius, int Part, uint[] Materials );

/// <summary>What an object is made of for one role.</summary>
public sealed record CollisionBody( CollisionRole Role, IReadOnlyList<CollisionShape> Shapes );

/// <summary>What an object collides as: a body for each role it has shapes of its own for. One without any is passed through.</summary>
public sealed record ObjectCollision( IReadOnlyList<CollisionBody> Bodies )
{
	public IEnumerable<CollisionShape> For( CollisionRole role ) => Bodies.Where( b => b.Role == role ).SelectMany( b => b.Shapes );
}

public interface ICollisionReader
{
	// What the object drawn as a mesh collides as; null where the game doesn't say.
	ObjectCollision Read( AssetDatabase db, string mesh );

	// Whether the game has things pass through the object drawn as a mesh: a decal, a vine, a mountain on the horizon.
	bool IsPassedThrough( AssetDatabase db, string mesh );
}
