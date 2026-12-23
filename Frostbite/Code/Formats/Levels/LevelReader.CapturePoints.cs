using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Frostbite.Ebx;

namespace Frostbite.Levels;

/// <summary>
/// A flag players capture: who holds it as the level starts, where it can be taken and how fast it turns.
/// GameMode is the layer it's in (ConquestLarge0, say); a level holds every mode's flags.
/// Area is an outline (world space, Frostbite's frame) standing AreaHeight up from its points; with none, Radius around the flag is its area.
/// </summary>
public sealed record LevelCapturePoint( string Label, string GameMode, Matrix Transform, int InitialTeam, float Radius, IReadOnlyList<Vector3> Area, float AreaHeight,
	float TimeToGetControl, float TimeToLoseControl, float ReturnMultiplier, int MinPlayers, float MaxMultiplier, float AddedMultiplierPerPlayer );

/// <summary>
/// Conquest's flags: the capture points in the mode's flag prefabs, the outlines the level links them to, and the flag's look for each side.
/// </summary>
public sealed partial class LevelReader
{
	public List<LevelCapturePoint> CapturePoints { get; } = new();

	/// <summary>
	/// The faction id each team plays, team 1 first.
	/// </summary>
	public int[] TeamFactions { get; private set; } = { 0, 1 };

	/// <summary>
	/// The flag's colour map for each faction, then the neutral one last; null where the level has none.
	/// </summary>
	public string[] FlagTextures { get; } = new string[4];

	readonly List<string> _blueprintStack = new();
	readonly List<(int Point, string Key)> _captureKeys = new();
	readonly List<(object Source, int SourceField, object Target, int TargetField)> _rawLinks = new();
	readonly Dictionary<string, (EbxObject Shape, Matrix World)> _shapes = new();
	readonly List<long> _flagVariations = new();

	// A mode's flag prefab names its flag according to the game's capture point prefab pattern.
	static readonly Regex ModeLayer = new( @"^[a-z]+\d$", RegexOptions.IgnoreCase );
	Regex _flagLetter;
	static readonly Regex TypedValue = new( @"^[A-Za-z]\w* ("".*""|-?[\d.].*|True|False)$" );

	void ReadCapturePoint( EbxObject point, Matrix parent )
	{
		if ( _flagLetter is null && !string.IsNullOrEmpty( _db.Conventions.CapturePointPrefabPattern ) )
			_flagLetter = new Regex( _db.Conventions.CapturePointPrefabPattern, RegexOptions.IgnoreCase );
		if ( _flagLetter is null ) return;

		string label = null;
		for ( int i = _blueprintStack.Count - 1; i >= 0 && label is null; i-- )
		{
			var name = _blueprintStack[i];
			if ( name is null ) continue;
			// An HQ can't be taken.
			if ( name.Contains( "_hq", StringComparison.OrdinalIgnoreCase ) ) return;
			if ( _flagLetter.Match( name ) is { Success: true } m ) label = m.Groups[1].Value.ToUpperInvariant();
		}
		if ( label is null ) return;
		var mode = _blueprintStack.Select( n => n?[(n.LastIndexOf( '/' ) + 1)..] ).LastOrDefault( n => n is not null && ModeLayer.IsMatch( n ) );

		CapturePoints.Add( new LevelCapturePoint( label, mode, parent, ToInt( FieldValue( point, "InitialOwnerTeam" ) ),
			Convert.ToSingle( FieldValue( point, "CaptureRadius" ) ?? 0f, CultureInfo.InvariantCulture ), Array.Empty<Vector3>(), 0,
			point.Get( "TimeToGetControl", 20f ), point.Get( "TimeToLoseControl", 20f ), point.Get( "ReturnMultiplier", 1f ),
			Math.Max( 1, ToInt( point["MinNrToTakeControl"] ) ), point.Get( "MaxCaptureMultiplier", 4f ), point.Get( "AddedMultiplierPerPlayer", 0.34f ) ) );
		_captureKeys.Add( (CapturePoints.Count - 1, KeyOf( point, Deref( _currentWorld?["Interface"] ), _path, parent )) );

		// The flag's looks, one per faction then neutral, switched by who holds it.
		if ( _flagVariations.Count == 0 )
			foreach ( var o in _currentWorld?.GetArray( "Objects" ).Select( Deref ) ?? Enumerable.Empty<EbxObject>() )
				if ( o?.Type == "ObjectVariationMultiSwitchEntityData" )
					foreach ( var v in o.GetArray( "Variations" ) )
						_flagVariations.Add( Resolve( v )?.Root?["NameHash"] is { } hash ? Convert.ToInt64( hash ) & 0xffffffff : 0 );
	}

	// An entity's field: what the world's interface passes into it, else its own.
	object FieldValue( EbxObject entity, string field )
	{
		int id = FieldHash( field );
		var iface = Deref( _currentWorld?["Interface"] );
		foreach ( var c in _currentWorld?.GetArray( "PropertyConnections" ).Select( Deref ) ?? Enumerable.Empty<EbxObject>() )
			if ( c is not null && ReferenceEquals( Deref( c["Target"] ), entity ) && ToInt( c["TargetFieldId"] ) == id && ReferenceEquals( Deref( c["Source"] ), iface )
				&& _fieldValues.TryGetValue( ToInt( c["SourceFieldId"] ), out var value ) )
			{
				if ( value is null ) return null;
				// Some name their type first: Float32 50, CString "A".
				if ( TypedValue.Match( value ) is { Success: true } typed ) value = typed.Groups[1].Value.Trim( '"' );
				return int.TryParse( value, out var i ) ? i : float.TryParse( value, NumberStyles.Float, CultureInfo.InvariantCulture, out var f ) ? f : value;
			}
		return entity[field];
	}

	// A world's links, kept to follow a flag's area out through its prefabs.
	void KeepLinks( EbxObject world, Matrix parent )
	{
		var iface = Deref( world["Interface"] );
		foreach ( var c in world.GetArray( "LinkConnections" ).Select( Deref ) )
		{
			if ( c is null ) continue;
			if ( Deref( c["Target"] ) is { Type: "VolumeVectorShapeData" or "OBBData" } shape ) _shapes[KeyOf( shape, iface, _path, parent )] = (shape, parent);
			var source = Endpoint( c["Source"], iface, parent );
			var target = Endpoint( c["Target"], iface, parent );
			if ( source is not null && target is not null ) _rawLinks.Add( (source, ToInt( c["SourceFieldId"] ), target, ToInt( c["TargetFieldId"] )) );
		}
	}

	void ResolveCapturePoints( EbxObject levelRoot, string levelName )
	{
		if ( CapturePoints.Count == 0 ) return;
		ResolveCaptureAreas();
		ReadTeamFactions( levelRoot );
		ReadFlagTextures( levelName );
	}

	// Follows each flag's area link out through its prefabs' interfaces to the outline the level gives it.
	void ResolveCaptureAreas()
	{
		foreach ( var (point, key) in _captureKeys )
		{
			if ( LinkedShapes( key, AreaLink ).FirstOrDefault() is not { } found ) continue;
			var (area, height) = AreaOf( _shapes[found].Shape, _shapes[found].World );
			if ( area.Length >= 3 ) CapturePoints[point] = CapturePoints[point] with { Area = area, AreaHeight = height };
		}
	}

	// A link's far end; an outline in another partition is kept where that partition was placed.
	string LinkEnd( object end )
	{
		var key = ResolveEnd( end );
		if ( key is null || end is not EbxImport x || _shapes.ContainsKey( key ) || !_partitionPlace.TryGetValue( x.FileGuid, out var place ) ) return key;
		var o = Resolve( new EbxPointer { External = x } )?.Objects.FirstOrDefault( p => p.InstanceGuid == x.ClassGuid );
		if ( o?.Type is "VolumeVectorShapeData" or "OBBData" ) _shapes[key] = (o, place.World);
		return key;
	}

	static (Vector3[] Points, float Height) AreaOf( EbxObject shape, Matrix world )
	{
		if ( shape.Type == "OBBData" )
		{
			var at = (shape.GetObject( "Transform" ) is { } lt ? ToMatrix( lt ) : Matrix.Identity) * world;
			var e = shape.GetObject( "HalfExtents" );
			float x = e?.Get( "x", 1f ) ?? 1, y = e?.Get( "y", 1f ) ?? 1, z = e?.Get( "z", 1f ) ?? 1;
			var corners = new[] { new Vector3( -x, -y, -z ), new Vector3( x, -y, -z ), new Vector3( x, -y, z ), new Vector3( -x, -y, z ) };
			return (corners.Select( c => at.Transform( c ) ).ToArray(), y * 2);
		}
		var points = shape.GetArray( "Points" ).Select( Deref ).Where( p => p is not null )
			.Select( p => world.Transform( new Vector3( p.Get( "x", 0f ), p.Get( "y", 0f ), p.Get( "z", 0f ) ) ) ).ToArray();
		return (points, shape.Get( "Height", 10f ));
	}

	void ReadTeamFactions( EbxObject levelRoot )
	{
		var description = levelRoot?.GetObject( "LevelDescription" );
		foreach ( var c in description?.GetArray( "Components" ).Select( Deref ) ?? Enumerable.Empty<EbxObject>() )
			if ( c?["DefaultTeam1Faction"] is { } one && c["DefaultTeam2Faction"] is { } two )
			{
				TeamFactions = new[] { ToInt( one ), ToInt( two ) };
				return;
			}
	}

	// Each look of the flag names its colour map in the level's variation databases.
	void ReadFlagTextures( string levelName )
	{
		if ( _flagVariations.Count == 0 ) return;
		var wanted = new Dictionary<long, int>();
		for ( int i = 0; i < _flagVariations.Count && i < FlagTextures.Length; i++ )
			if ( _flagVariations[i] != 0 ) wanted.TryAdd( _flagVariations[i], i );
		var folder = levelName[..(levelName.LastIndexOf( '/' ) + 1)];
		foreach ( var (look, textureName) in _db.Formats.Materials.VariationDiffuses( _db, folder, wanted ) )
			FlagTextures[look] = textureName;
	}
}
