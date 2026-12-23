using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Levels;

/// <summary>
/// An outline (world space, Frostbite's frame) players of a team (1 or 2, or 0 for both) are kept in, or where it's
/// restricted, out of. Stage is the part of the match it's for, from 0; -1 where it's for all of it.
/// </summary>
public sealed record LevelMapArea( int Team, bool Restricted, int Stage, Vector3[] Points );

/// <summary>
/// A marker the level puts on the map, and the prefab it stands in. Icon is the game's own number for what it marks. Team is who it belongs to,
/// 0 for no one. Stage is the part of the match it's for, from 0; -1 where it's for all of it.
/// </summary>
public sealed record LevelMapMarker( string Label, string Prefab, int Icon, int Team, int Stage, Matrix Transform );

/// <summary>
/// What the game mode's logic puts on the map: its combat areas, its markers, and the stages it goes through.
/// A stage is a placed prefab holding a combat area whose events go to another such: each hands over to the next.
/// A marker is a stage's where events go between its prefab and the stage's.
/// </summary>
public sealed partial class LevelReader
{
	static readonly int AreaLink = FieldHash( "Geometry" ), RestrictedLink = FieldHash( "RestrictedAreas" );

	public List<LevelMapArea> MapAreas { get; } = new();
	public List<LevelMapMarker> MapMarkers { get; } = new();

	/// <summary>How many stages the game mode goes through; 0 where it has none.</summary>
	public int MapStages { get; private set; }

	// Placed logic prefabs, which aren't read for things to place, and the combat area triggers met outside them.
	readonly List<(string Key, string Prefab)> _logicPrefabs = new();
	readonly List<(string Key, int Team)> _areaTriggers = new();
	readonly List<(string Path, string Id, LevelMapMarker Marker)> _markers = new();
	Dictionary<(string, int), List<(string, int)>> _links;

	void KeepLogicPrefab( EbxObject reference )
	{
		if ( !reference.Get( "Excluded", false ) && reference["Blueprint"] is EbxPointer { External: { } x } && _db.ResolveFileGuid( x.FileGuid, "" ) is { } name )
			_logicPrefabs.Add( ($"{_path}/{IdOf( reference )}", name) );
	}

	void KeepAreaTrigger( EbxObject trigger ) => _areaTriggers.Add( ($"{_path}/{IdOf( trigger )}", TeamOf( trigger )) );

	static int TeamOf( EbxObject trigger ) => trigger.Get( "IsTeamSpecific", false ) ? ToInt( trigger["Team"] ) : 0;

	// A team, which an interface's value gives by name: TeamId Team2.
	static int TeamValue( object value ) => value is string named ? named.EndsWith( "Team1", StringComparison.Ordinal ) ? 1 : named.EndsWith( "Team2", StringComparison.Ordinal ) ? 2 : 0 : ToInt( value );

	void KeepMarker( EbxObject marker, Matrix parent )
	{
		var label = FieldValue( marker, "NameLetter" )?.ToString();
		_markers.Add( (_path, IdOf( marker ), new LevelMapMarker( string.IsNullOrEmpty( label ) ? null : label, _blueprintStack.LastOrDefault(), ToInt( marker["HudIcon"] ), TeamValue( FieldValue( marker, "OwnerTeam" ) ), -1,
			(marker.GetObject( "Transform" ) is { } at ? ToMatrix( at ) : Matrix.Identity) * parent )) );
	}

	void ResolveMap()
	{
		// Each combat area's outlines, by the prefab placed for it.
		var areas = new List<(string Key, LevelMapArea Area)>();
		var known = new Dictionary<string, List<(int Field, int Team, bool Restricted, string Within)>>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (key, prefab) in _logicPrefabs )
			foreach ( var (field, team, restricted, within) in AreaFields( prefab, known, 0 ) )
				if ( !OffInMode( key + within ) ) foreach ( var outline in Outlines( key, field ) ) areas.Add( (key, new LevelMapArea( team, restricted, -1, outline )) );
		foreach ( var (key, team) in _areaTriggers )
		{
			if ( OffInMode( key ) ) continue;
			var place = key[..key.LastIndexOf( '/' )];
			foreach ( var outline in Outlines( key, AreaLink ) ) areas.Add( (place, new LevelMapArea( team, false, -1, outline )) );
			foreach ( var outline in Outlines( key, RestrictedLink ) ) areas.Add( (place, new LevelMapArea( team, true, -1, outline )) );
		}

		var stages = areas.Count > 0 || _markers.Count > 0 ? Stages( areas ) : new();
		MapStages = stages.Values.Distinct().Count();
		foreach ( var (key, area) in areas ) MapAreas.Add( area with { Stage = stages.GetValueOrDefault( key, -1 ) } );
		foreach ( var (path, id, marker) in _markers )
		{
			if ( OffInMode( $"{path}/{id}" ) ) continue;
			int stage = -1;
			for ( var at = path; stage < 0 && at.Length > 0; at = at[..at.LastIndexOf( '/' )] ) stage = stages.GetValueOrDefault( at, -1 );
			MapMarkers.Add( marker with { Stage = stage } );
		}
	}

	// The fields a logic prefab links its combat area triggers' outlines out through, itself or by the prefabs in it, and the path to those.
	List<(int Field, int Team, bool Restricted, string Within)> AreaFields( string prefab, Dictionary<string, List<(int, int, bool, string)>> known, int depth )
	{
		if ( known.TryGetValue( prefab, out var fields ) ) return fields;
		known[prefab] = fields = new();
		if ( depth > 8 || !_db.Ebx.ContainsKey( prefab ) || _db.GetPartition( prefab )?.Root is not { } root || Deref( root["Interface"] ) is not { } iface ) return fields;
		foreach ( var c in root.GetArray( "LinkConnections" ).Select( Deref ) )
		{
			if ( c is null || !ReferenceEquals( Deref( c["Target"] ), iface ) || Deref( c["Source"] ) is not { } source ) continue;
			int from = ToInt( c["SourceFieldId"] ), to = ToInt( c["TargetFieldId"] );
			if ( source.Type == "CombatAreaTriggerEntityData" )
			{
				if ( from == AreaLink || from == RestrictedLink ) fields.Add( (to, TeamOf( source ), from == RestrictedLink, "") );
			}
			else if ( source["Blueprint"] is EbxPointer { External: { } x } && _db.ResolveFileGuid( x.FileGuid, "" ) is { } inner )
				foreach ( var (field, team, restricted, within) in AreaFields( inner, known, depth + 1 ) )
					if ( field == from ) fields.Add( (to, team, restricted, $"/{IdOf( source )}{within}") );
		}
		return fields;
	}

	IEnumerable<Vector3[]> Outlines( string key, int field ) =>
		LinkedShapes( key, field ).Select( s => AreaOf( _shapes[s].Shape, _shapes[s].World ).Points ).Where( p => p.Length >= 3 );

	// The shapes a field links to, followed through the interfaces of the prefabs between.
	IEnumerable<string> LinkedShapes( string key, int field )
	{
		var links = Links();
		var seen = new HashSet<(string, int)>();
		var queue = new Queue<(string, int)>();
		queue.Enqueue( (key, field) );
		while ( queue.Count > 0 )
		{
			var at = queue.Dequeue();
			if ( !seen.Add( at ) || !links.TryGetValue( at, out var targets ) ) continue;
			foreach ( var t in targets )
				if ( _shapes.ContainsKey( t.Item1 ) ) yield return t.Item1;
				else queue.Enqueue( t );
		}
	}

	Dictionary<(string, int), List<(string, int)>> Links()
	{
		if ( _links is not null ) return _links;
		_links = new();
		foreach ( var (source, sf, target, tf) in _rawLinks )
		{
			if ( ResolveEnd( source ) is not { } s || LinkEnd( target ) is not { } t ) continue;
			if ( !_links.TryGetValue( (s, sf), out var list ) ) _links[(s, sf)] = list = new();
			list.Add( (t, tf) );
		}
		return _links;
	}

	// The stage of each prefab that has one, by where it's placed: those with a combat area, in a chain, then what
	// trades events with them alone. The match opens the map up as it goes, so it starts at the chain's smaller end.
	Dictionary<string, int> Stages( List<(string Key, LevelMapArea Area)> areas )
	{
		var stages = new Dictionary<string, int>();
		var sizes = areas.Where( a => !a.Area.Restricted ).GroupBy( a => a.Key ).ToDictionary( g => g.Key, g => g.Sum( a => SizeOf( a.Area.Points ) ) );
		if ( sizes.Count < 2 ) return stages;

		var near = new Dictionary<string, HashSet<string>>();
		foreach ( var (source, _, target, _) in _rawEdges )
		{
			if ( ResolveEnd( source ) is not { } s || ResolveEnd( target ) is not { } t || s == t || !sizes.ContainsKey( s ) && !sizes.ContainsKey( t ) ) continue;
			(near.TryGetValue( s, out var a ) ? a : near[s] = new()).Add( t );
			(near.TryGetValue( t, out var b ) ? b : near[t] = new()).Add( s );
		}
		List<string> Next( string key ) => near.TryGetValue( key, out var all ) ? all.Where( sizes.ContainsKey ).ToList() : new();

		var ends = sizes.Keys.Where( k => Next( k ).Count == 1 ).OrderBy( k => sizes[k] ).ToList();
		if ( ends.Count != 2 ) return stages;
		for ( var at = ends[0]; at is not null; at = Next( at ).FirstOrDefault( k => !stages.ContainsKey( k ) ) ) stages[at] = stages.Count;
		foreach ( var (key, others) in near )
		{
			if ( sizes.ContainsKey( key ) ) continue;
			var of = others.Where( stages.ContainsKey ).Select( o => stages[o] ).Distinct().ToList();
			if ( of.Count == 1 ) stages[key] = of[0];
		}
		return stages;
	}

	/// <summary>
	/// Whether the mode plays with a marker. The ones it has to spare stand in rows, all at one height, outside its
	/// combat areas or partly under them; and where the mode has stages, a spare is in none.
	/// </summary>
	public bool IsPlayed( LevelMapMarker marker )
	{
		if ( MapStages > 0 && marker.Stage < 0 ) return false;
		if ( !MapAreas.Any( a => !a.Restricted ) ) return true;
		if ( !Within( marker ) ) return false;
		return marker.Stage >= 0 || !MapMarkers.Any( m => m.Prefab == marker.Prefab && m.Icon == marker.Icon && !Within( m )
			&& InRow( m.Transform.Translation - marker.Transform.Translation ) );
	}

	static bool InRow( Vector3 apart ) => MathF.Abs( apart.y ) < 0.01f && MathF.Min( MathF.Abs( apart.x ), MathF.Abs( apart.z ) ) < 0.01f;

	bool Within( LevelMapMarker marker ) => MapAreas.Any( a => !a.Restricted && Encloses( a.Points, marker.Transform.Translation ) );

	// Whether an outline goes round a place on the ground.
	static bool Encloses( Vector3[] outline, Vector3 at )
	{
		bool inside = false;
		for ( int i = 0, j = outline.Length - 1; i < outline.Length; j = i++ )
		{
			var (a, b) = (outline[i], outline[j]);
			if ( (a.z > at.z) != (b.z > at.z) && at.x < a.x + (at.z - a.z) * (b.x - a.x) / (b.z - a.z) ) inside = !inside;
		}
		return inside;
	}

	static float SizeOf( Vector3[] outline )
	{
		float twice = 0;
		for ( int i = 0, j = outline.Length - 1; i < outline.Length; j = i++ ) twice += outline[j].x * outline[i].z - outline[i].x * outline[j].z;
		return MathF.Abs( twice ) / 2;
	}
}
