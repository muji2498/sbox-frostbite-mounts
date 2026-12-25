using System.Collections.Generic;

namespace Frostbite.Resources;

/// <summary>Two pieces of a structure that hold on to each other, and the area they touch over, in square metres.</summary>
public readonly record struct StructureLink( int A, int B, float Area );

/// <summary>
/// A piece of a structure: what it's made of (a packed material), and what it falls apart into, the place in the structure's list of
/// clusters of debris (-1 for none) and the most of that cluster's pieces it leaves.
/// </summary>
public readonly record struct StructurePiece( uint Material, int Debris, int MostDebris );

/// <summary>
/// How a building or a wall comes apart: its pieces, each the part of its mesh with the same number, and which of them hold on to each
/// other. One that isn't fixed falls once nothing holds it to one that is.
/// </summary>
public sealed record Structure( IReadOnlyList<StructurePiece> Pieces, IReadOnlyList<StructureLink> Links );

public interface IStructureReader
{
	// How the object drawn as a mesh comes apart; null for one that doesn't.
	Structure Read( AssetDatabase db, string mesh );
}
