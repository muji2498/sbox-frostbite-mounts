using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Levels;

/// <summary>
/// A box (its World and Extents, half its size), a ball (World's origin and Radius), or an outline (Points) as high as Height.
/// </summary>
public sealed record LevelShape( Matrix World, Vector3 Extents = default, float Radius = 0, Vector3[] Points = null, float Height = 0 );

/// <summary>
/// Where an environment shows: wholly inside any of the shapes, fading out over Fade meters round them.
/// </summary>
public sealed record LevelProximity( IReadOnlyList<LevelShape> Shapes, float Fade );

/// <summary>
/// An environment laid over the level's while the camera is in one of its areas, as an interior's is. Look is the level's with it wholly on.
/// </summary>
public sealed record LevelInterior( string Environment, LevelEnvironment Look, IReadOnlyList<LevelProximity> Areas );

public sealed partial class LevelReader
{
	/// <summary>The environments areas switch on, those laid over the others last.</summary>
	public List<LevelInterior> Interiors { get; } = new();

	// What AreaProximityEntityData is linked to its shapes by.
	const int ProximityAreaLink = 838548383;

	// Each end as it's placed: an object of the world it's read in stands where that stands, another partition's where that one does.
	readonly List<(object Source, object Target, Matrix Parent, bool Link)> _proximityEnds = new();

	void KeepProximities( EbxObject world, Matrix parent )
	{
		foreach ( var (field, link) in new[] { ("LinkConnections", true), ("PropertyConnections", false) } )
			foreach ( var c in world.GetArray( field ).Select( Deref ) )
			{
				if ( c is null || ToInt( c[link ? "SourceFieldId" : "TargetFieldId"] ) != (link ? ProximityAreaLink : VisibilityField) ) continue;
				// Another partition's end is looked at once all are placed.
				if ( Deref( c["Source"] ) is { } s && s.Type != "AreaProximityEntityData" ) continue;
				_proximityEnds.Add( (c["Source"], c["Target"], parent, link) );
			}
	}

	(EbxObject Object, Matrix World)? Placed( object end, Matrix parent )
	{
		if ( Deref( end ) is { } o ) return (o, parent);
		if ( end is not EbxPointer { External: { } x } || !_partitionPlace.TryGetValue( x.FileGuid, out var place ) ) return null;
		return Resolve( end )?.Objects.FirstOrDefault( p => p.InstanceGuid == x.ClassGuid ) is { } found ? (found, place.World) : null;
	}

	void ResolveInteriors( IReadOnlyList<EbxPartition> steady )
	{
		var shapes = new Dictionary<(EbxObject, Matrix), List<LevelShape>>();
		var shown = new List<((EbxObject Object, Matrix World) Proximity, EbxPartition Blueprint, int Priority)>();
		var waiting = new List<((EbxObject Object, Matrix World) Proximity, EbxPartition Blueprint, int Priority)>();
		var outline = new Dictionary<(EbxObject, Matrix), EbxObject>();
		foreach ( var (source, target, parent, link) in _proximityEnds )
		{
			if ( Placed( source, parent ) is not { Object.Type: "AreaProximityEntityData" } proximity || Placed( target, parent ) is not { } to ) continue;
			if ( link )
			{
				if ( ShapeOf( to.Object, to.World ) is not { } shape ) continue;
				(shapes.TryGetValue( proximity, out var list ) ? list : shapes[proximity] = new()).Add( shape );
				outline.TryAdd( proximity, to.Object );
			}
			else if ( to.Object.Type == "VisualEnvironmentReferenceObjectData" && !to.Object.Get( "Excluded", false )
				// Split screen's second player has a copy of each.
				&& ToInt( proximity.Object["LocalPlayerId"] ) is 0 or 255
				&& Resolve( to.Object["Blueprint"] ) is { Root.Type: "VisualEnvironmentBlueprint" } blueprint )
				(proximity.Object.Get( "AutoStart", true ) ? shown : waiting).Add( (proximity, blueprint, PriorityOf( blueprint )) );
		}

		// The ones logic starts share an area, one for each weather or time of day: the one not named for any, else the preferred.
		foreach ( var same in waiting.Where( w => outline.ContainsKey( w.Proximity ) ).GroupBy( w => outline[w.Proximity] ) )
			shown.Add( same.OrderBy( w => WeatherRank( w.Blueprint.Root["Name"] as string ) ).First() );

		foreach ( var group in shown.GroupBy( s => s.Blueprint ).OrderBy( g => g.First().Priority ) )
		{
			var areas = group.DistinctBy( s => s.Proximity ).Where( s => shapes.ContainsKey( s.Proximity ) )
				.Select( s => new LevelProximity( shapes[s.Proximity], s.Proximity.Object.Get( "ProximityDistance", 0f ) ) ).ToList();
			if ( areas.Count > 0 && LevelEnvironment.With( _db, steady, group.Key ) is { } look )
				Interiors.Add( new LevelInterior( group.Key.Root["Name"] as string, look, areas ) );
		}
	}

	static int PriorityOf( EbxPartition blueprint ) =>
		ToInt( blueprint.Objects.FirstOrDefault( o => o.Type == "VisualEnvironmentEntityData" )?["Priority"] ?? 0 );

	static LevelShape ShapeOf( EbxObject shape, Matrix world )
	{
		switch ( shape.Type )
		{
			case "OBBData":
				var (box, extents) = Box( shape, world );
				return new LevelShape( box, extents );
			case "SphereData":
				var at = shape.GetObject( "Position" );
				var middle = at is null ? Vector3.Zero : new Vector3( at.Get( "x", 0f ), at.Get( "y", 0f ), at.Get( "z", 0f ) );
				return new LevelShape( Matrix.CreateTranslation( middle ) * world, Radius: shape.Get( "Radius", 0f ) );
			case "VolumeVectorShapeData":
				var (points, height) = AreaOf( shape, world );
				return points.Length >= 3 ? new LevelShape( Matrix.Identity, Points: points, Height: height ) : null;
			default:
				return null;
		}
	}
}
