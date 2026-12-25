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
	// Disabled, it's whole whatever hits it, until ReadyBuildings has read what it breaks into.
	void AddStructure( GameObject go, int structure, string mesh, uint variation, int index )
	{
		var building = go.AddComponent<FrostbiteStructure>( false );
		building.Key = $"{LevelKey}&{index}";
		building.Mount = Host.Ident;
		building.Mesh = mesh;
		building.Variation = variation;
		building.Level = levelName;
		building.Scenery = LevelKey;
		building.Index = structure;
	}

	// Notes what goes with a wall it's on, disabled until ReadyBuildings finds it on one.
	void NoteFixture( GameObject go, LevelMesh mesh, uint variation )
	{
		if ( mesh is not { Fixture: not null, Mover: < 0, Animation: < 0, Explosive: < 0, Enabled: < 0, Visible: < 0, Breakable: < 0 } ) return;
		var fixture = go.AddComponent<FrostbiteFixture>( false );
		fixture.Mount = Host.Ident;
		fixture.Mesh = mesh.Mesh;
		fixture.Variation = variation;
		fixture.Parts = mesh.Fixture;
	}

	// How far across, in inches, one thing made of several parts can be, a table say: it goes whole. A wider one is a row of them, windows say.
	const float WidestThing = 200;

	/// <summary>
	/// Reads what the level's buildings break into, finds what's fixed to their walls, and lets them come apart. Gives true
	/// after each bit of that, and false when there's nothing to do until more of the game's files are read, or waits for them.
	/// </summary>
	internal IEnumerable<bool> ReadyBuildings( GameObject root, LevelReader level, bool waits )
	{
		var buildings = root.Components.GetAll<FrostbiteStructure>( FindMode.EverythingInDescendants ).Where( b => !b.Enabled && b.Index >= 0 && b.Index < level.Structures.Count ).ToList();
		var kinds = buildings.DistinctBy( b => (b.Mesh, b.Variation) ).ToList();
		var reads = kinds.SelectMany( b => FrostbiteStructure.MeshesOf( Host, level.Structures[b.Index], b.Mesh, b.Variation ) )
			.GroupBy( r => r.Mesh ).ToDictionary( g => g.Key, g => g.Select( r => r.Read ).ToList() );
		using ( var ahead = Host.Database.ReadAhead( reads.Keys.ToList(), Host.HasLoaded, FrostbiteStreaming.Budget ) )
			while ( reads.Count > 0 )
			{
				var name = waits ? ahead.Take() : ahead.TryTake( out var ready ) ? ready : null;
				if ( name is null && !waits && !ahead.Finished ) { yield return false; continue; }
				name ??= reads.Keys.First();
				if ( !reads.Remove( name, out var all ) ) continue;
				foreach ( var read in all )
					foreach ( var _ in read() ) yield return true;
			}
		foreach ( var building in kinds )
			foreach ( var _ in FrostbiteStructure.EffectsOf( Host, level.Structures[building.Index] ) ) yield return true;

		var fixtures = root.Components.GetAll<FrostbiteFixture>( FindMode.EverythingInDescendants ).Where( f => !f.Enabled )
			.Select( f => (Fixture: f, Local: Model.Load( PathOf( f.Mesh ) )?.Bounds ?? default) ).ToList();
		foreach ( var building in buildings )
		{
			var pieces = level.Structures[building.Index].Pieces.Select( ( p, i ) => p.TakesAlong && !p.Fixed ? FrostbiteModelLoader.PlacedPart( Host, building.Mesh, i, building.Variation ) : null )
				.Where( m => m is not null ).Select( m => m.Bounds ).ToList();
			if ( pieces.Count > 0 && building.IsValid() )
			{
				var all = pieces.Aggregate( ( a, b ) => a.AddBBox( b ) ).Transform( building.WorldTransform );
				foreach ( var (fixture, local) in fixtures )
				{
					if ( !fixture.IsValid() || fixture.Enabled || !all.Overlaps( local.Transform( fixture.WorldTransform ) ) ) continue;
					var place = building.WorldTransform.ToLocal( fixture.WorldTransform );
					bool On( BBox thing ) => pieces.Any( p => FrostbiteFixture.Within( p, thing.Transform( place ) ) );
					bool row = fixture.Parts.Length > 0 && MathF.Max( local.Size.x, MathF.Max( local.Size.y, local.Size.z ) ) > WidestThing;
					if ( row ? !FrostbiteModelLoader.PlacedParts( Host, fixture.Mesh, fixture.Parts, fixture.Variation ).ToList().Any( part => part is not null && On( part.Bounds ) ) : !On( local ) ) continue;
					if ( !row ) fixture.Parts = Array.Empty<int>();
					fixture.Enabled = true;
				}
			}
			yield return true;
		}
		foreach ( var (fixture, _) in fixtures ) if ( fixture.IsValid() && !fixture.Enabled ) fixture.Destroy();
		foreach ( var building in buildings ) if ( building.IsValid() ) building.Enabled = true;
	}
}
