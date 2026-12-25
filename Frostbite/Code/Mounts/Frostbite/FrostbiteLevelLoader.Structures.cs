using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Levels;

namespace FrostbiteMounts;

/// <summary>
/// Buildings that come apart, and what goes with their walls.
/// </summary>
sealed partial class FrostbiteLevelLoader
{
	readonly HashSet<(string, uint)> _structuresRead = new();
	readonly List<(GameObject Go, LevelStructure Data, string Mesh, uint Variation)> _structures = new();
	readonly List<(GameObject Go, LevelMesh Mesh, BBox Local, BBox Bounds, uint Variation)> _fixtures = new();

	void AddStructure( GameObject go, int structure, LevelStructure data, string mesh, uint variation, int index )
	{
		if ( _structuresRead.Add( (mesh, variation) ) ) FrostbiteStructure.ReadAhead( Host, data, mesh, variation );
		var building = go.AddComponent<FrostbiteStructure>( false );
		building.Key = $"{LevelKey}&{index}";
		building.Mount = Host.Ident;
		building.Mesh = mesh;
		building.Variation = variation;
		building.Level = levelName;
		building.Scenery = LevelKey;
		building.Index = structure;
		building.Enabled = true;
		_structures.Add( (go, data, mesh, variation) );
	}

	// Notes what goes with a wall it's on, if it turns out to be on one.
	void NoteFixture( GameObject go, LevelMesh mesh, Model model, uint variation )
	{
		if ( mesh is not { Fixture: not null, Mover: < 0, Animation: < 0, Explosive: < 0, Enabled: < 0, Visible: < 0, Breakable: < 0 } ) return;
		_fixtures.Add( (go, mesh, model.Bounds, model.Bounds.Transform( go.WorldTransform ), variation) );
	}

	// How far across, in inches, one thing made of several parts can be, a table say: it goes whole. A wider one is a row of them, windows say.
	const float WidestThing = 200;

	void AddFixtures()
	{
		var known = new HashSet<GameObject>();
		foreach ( var (building, data, mesh, variation) in _structures )
		{
			var pieces = data.Pieces.Select( ( p, i ) => p.TakesAlong && !p.Fixed ? FrostbiteModelLoader.PlacedPart( Host, mesh, i, variation ) : null )
				.Where( m => m is not null ).Select( m => m.Bounds ).ToList();
			if ( pieces.Count == 0 ) continue;
			var all = pieces.Aggregate( ( a, b ) => a.AddBBox( b ) ).Transform( building.WorldTransform );
			foreach ( var (go, placed, local, bounds, other) in _fixtures )
			{
				if ( !all.Overlaps( bounds ) || known.Contains( go ) ) continue;
				var place = building.WorldTransform.ToLocal( go.WorldTransform );
				bool On( BBox thing ) => pieces.Any( p => FrostbiteFixture.Within( p, thing.Transform( place ) ) );
				bool row = placed.Fixture.Length > 0 && MathF.Max( local.Size.x, MathF.Max( local.Size.y, local.Size.z ) ) > WidestThing;
				if ( row )
				{
					FrostbiteModelLoader.ReadPlacedParts( Host, placed.Mesh, placed.Fixture, other );
					if ( !placed.Fixture.Any( i => FrostbiteModelLoader.PlacedPart( Host, placed.Mesh, i, other ) is { } part && On( part.Bounds ) ) ) continue;
				}
				else if ( !On( local ) ) continue;
				known.Add( go );
				var fixture = go.AddComponent<FrostbiteFixture>();
				fixture.Mount = Host.Ident;
				fixture.Mesh = placed.Mesh;
				fixture.Variation = other;
				fixture.Parts = row ? placed.Fixture : Array.Empty<int>();
			}
		}
		_structures.Clear();
		_fixtures.Clear();
	}
}
