using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Levels;

/// <summary>A building or a wall that comes apart, its pieces numbered as its mesh's parts.</summary>
/// <param name="Pieces">What it's made of.</param>
/// <param name="Links">The pieces that hold on to each other. One that isn't fixed falls once nothing holds it to one that is.</param>
/// <param name="Debris">What its pieces can fall apart into.</param>
public sealed record LevelStructure( LevelStructurePiece[] Pieces, (int A, int B)[] Links, LevelDebris[] Debris );

/// <param name="Health">The damage it takes to break it, in points.</param>
/// <param name="Fixed">Never breaks, and holds up the rest.</param>
/// <param name="Fragile">Glass, say: goes at any hit that counts, and with a piece it's set in.</param>
/// <param name="Material">What it's made of, by its place in a level's material grid.</param>
/// <param name="Effects">What's played where it was.</param>
/// <param name="Sound">What's heard as it breaks; null for nothing.</param>
/// <param name="Leaves">What shows once it's gone (bars sticking out of the edge, say) or comes down in its place.</param>
/// <param name="Debris">Which of the structure's debris it falls apart into, -1 for none.</param>
/// <param name="MostDebris">The most pieces of that.</param>
/// <param name="TakesAlong">Whether the fixed objects on it, a radiator say, go with it.</param>
public sealed record LevelStructurePiece( float Health, bool Fixed, bool Fragile, int Material, LevelPieceEffect[] Effects, string Sound, LevelPieceMesh[] Leaves,
	int Debris, int MostDebris, bool TakesAlong );

/// <param name="Falling">What falls instead of a mesh that stays; null for that.</param>
public readonly record struct LevelPieceMesh( string Mesh, Matrix Transform, LevelDebris Falling );

/// <summary>Lumps that lie about for a while: a mesh whose parts each move by themselves.</summary>
/// <param name="Lifetime">For how long, in seconds.</param>
/// <param name="MostAtOnce">How many can lie about at a time.</param>
public sealed record LevelDebris( string Mesh, int Parts, float Lifetime, int MostAtOnce );

/// <summary>
/// Buildings and walls that come apart: a breakable model's pieces, by its blueprint and its Havok Destruction resource.
/// </summary>
public sealed partial class LevelReader
{
	public List<LevelStructure> Structures { get; } = new();

	readonly Dictionary<EbxObject, int> _structureOf = new( ReferenceEqualityComparer.Instance );

	int StructureOf( EbxObject entity )
	{
		if ( entity?.Type != "BreakableModelEntityData" || _db.Formats.Structures is null ) return -1;
		if ( _structureOf.TryGetValue( entity, out var known ) ) return known;
		int index = -1;
		try
		{
			if ( MeshOf( entity ) is { } mesh && _db.Formats.Structures.Read( _db, mesh ) is { } structure )
			{
				var components = entity.GetArray( "Components" ).Select( Deref ).Where( c => c is not null ).ToList();
				var parts = components.Where( c => c.Type == "BreakablePartComponentData" ).ToDictionary( c => ToInt( c["PartIndex"] ) );
				var debris = components.FirstOrDefault( c => c.Type == "BreakableControllerComponentData" )?.GetArray( "DebrisClusters" ).Select( DebrisOf ).ToArray();
				Structures.Add( new LevelStructure( structure.Pieces.Select( ( p, i ) => PieceOf( parts.GetValueOrDefault( i ), p ) ).ToArray(),
					structure.Links.Select( l => (l.A, l.B) ).ToArray(), debris ?? Array.Empty<LevelDebris>() ) );
				index = Structures.Count - 1;
			}
		}
		catch ( Exception e ) { Warnings.Add( $"couldn't read how {MeshOf( entity )} comes apart: {e.Message}" ); }
		_structureOf[entity] = index;
		return index;
	}

	LevelStructurePiece PieceOf( EbxObject part, Resources.StructurePiece piece )
	{
		int material = MaterialGrid.IndexOf( piece.Material );
		if ( part is null ) return new LevelStructurePiece( 0, true, false, material, Array.Empty<LevelPieceEffect>(), null, Array.Empty<LevelPieceMesh>(), -1, 0, false );
		var effects = EffectsOf( part );
		var leaves = part.GetArray( "Objects" ).Select( Deref ).Where( o => o?.Type == "ReferenceObjectData" )
			.Select( o => (Object: o, Entity: Deref( Resolve( o["Blueprint"] ) is { Root: { Type: "ObjectBlueprint" } root } ? root["Object"] : null )) )
			.Where( o => o.Entity is not null && MeshOf( o.Entity ) is not null )
			.Select( o => new LevelPieceMesh( MeshOf( o.Entity ), Transform( o.Object ), o.Entity.Type == "DebrisClusterData" ? ClusterOf( o.Entity ) : null ) ).ToArray();
		return new LevelStructurePiece( ToInt( part["HealthPercentage"] ), part.Get( "Fixed", false ), part.Get( "Fragile", false ), material, effects,
			effects.Select( e => SoundOfEffect( e.Effect ) ).FirstOrDefault( s => s is not null ), leaves, piece.Debris, piece.MostDebris,
			part.Get( "DestroyNearbyStaticEntities", false ) );
	}

	readonly Dictionary<EbxObject, int[]> _fixtureOf = new( ReferenceEqualityComparer.Instance );

	// See LevelMesh.Fixture.
	int[] FixtureOf( EbxObject entity )
	{
		if ( entity?.Type != "StaticModelEntityData" || _db.Formats.Structures is null || entity.Get( "ExcludeFromNearbyObjectDestruction", false ) ) return null;
		if ( _fixtureOf.TryGetValue( entity, out var known ) ) return known;
		// One that's damaged by itself has its own wreck.
		var parts = DestructibleOf( entity ) >= 0 ? Array.Empty<int>() : entity.GetArray( "Components" ).Select( Deref ).Where( c => c?.Type == "PartComponentData" )
			.Select( c => c.GetArray( "HealthStates" ).Select( Deref ).Where( s => s is not null ).Select( s => ToInt( s["PartIndex"] ) ).ToArray() )
			.Where( s => s.Length > 1 && s[0] >= 0 && s[^1] < 0 ).Select( s => s[0] ).Distinct().ToArray();
		return _fixtureOf[entity] = parts.Length > 1 ? parts : Array.Empty<int>();
	}

	LevelDebris DebrisOf( object blueprint ) => Resolve( blueprint )?.Root is { Type: "ObjectBlueprint" } root && Deref( root["Object"] ) is { Type: "DebrisClusterData" } cluster ? ClusterOf( cluster ) : null;

	LevelDebris ClusterOf( EbxObject cluster ) => MeshOf( cluster ) is { } mesh
		? new LevelDebris( mesh, ToInt( cluster["CompositePartCount"] ), Convert.ToSingle( cluster["RuntimeClusterLifetime"] ?? 0f ), ToInt( cluster["MaxActivePartsCount"] ) )
		: null;
}
