using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Levels;

/// <summary>
/// Sub worlds the level's logic spawns as a match starts: with the game mode's own, or by a setting that tells the modes apart.
/// </summary>
public sealed partial class LevelReader
{
	static readonly int BoolInField = FieldHash( "In" );

	// Whether the world being read spawns a sub world as the level's mode starts: by an event that spawns the mode's own too,
	// or by a bool the mode alone settles. One waiting on anything else, a moment of the match say, isn't.
	bool SpawnedForGameMode( EbxObject reference )
	{
		if ( !_db.Conventions.GameModeSubWorlds || _gameMode is null || _currentWorld is not { } world ) return false;
		var spawns = world.GetArray( "EventConnections" ).Select( Deref ).Where( c => c is not null && EventId( c, "TargetEvent" ) == SpawnEvent ).ToList();
		var properties = world.GetArray( "PropertyConnections" ).Select( Deref ).Where( c => c is not null ).ToList();
		foreach ( var spawn in spawns.Where( c => ReferenceEquals( Find( c["Target"] ), reference ) ) )
		{
			int fired = EventId( spawn, "SourceEvent" );
			if ( spawns.Any( c => Same( c["Source"], spawn["Source"] ) && EventId( c, "SourceEvent" ) == fired
				&& Find( c["Target"] ) is { Type: "SubWorldReferenceObjectData" } other && !ReferenceEquals( other, reference ) && ForGameMode( other ) ) ) return true;
			if ( fired is OnTrueEvent or OnFalseEvent && ValueForGameMode( properties, spawn["Source"] ) == (fired == OnTrueEvent) ) return true;
		}
		return false;
	}

	// The value a bool entity has in the level's mode, null where more than the mode decides it.
	bool? ValueForGameMode( List<EbxObject> properties, object end, int depth = 0 )
	{
		if ( depth > 8 || Find( end ) is not { } entity ) return null;
		IEnumerable<bool?> Inputs( int? field = null ) => properties.Where( c => Same( c["Target"], end ) && (field is null || ToInt( c["TargetFieldId"] ) == field) )
			.Select( c => ValueForGameMode( properties, c["Source"], depth + 1 ) );
		switch ( entity.Type )
		{
			case "InclusionSettingEntityData" when "GameMode".Equals( entity["Setting"] as string, StringComparison.OrdinalIgnoreCase ):
				return entity.GetArray( "Settings" ).OfType<string>().Any( m => m.Equals( _gameMode, StringComparison.OrdinalIgnoreCase ) );
			case "CompareBoolEntityData": return Inputs( CompareBoolField ).FirstOrDefault();
			case "BoolEntityData":
			case "SyncedBoolEntityData":
			case "NotEntityData":
				var value = Inputs( BoolInField ).FirstOrDefault();
				return entity.Type == "NotEntityData" ? !value : value;
			case "AndEntityData":
				var all = Inputs().ToList();
				return all.Contains( false ) ? false : all.Count == 0 || all.Contains( null ) ? null : true;
			case "OrEntityData":
				var any = Inputs().ToList();
				return any.Contains( true ) ? true : any.Count == 0 || any.Contains( null ) ? null : false;
			default: return null;
		}
	}

	// A sub world there from the match's start to its end has no switch: its meshes are placed like the level's own.
	void KeepSpawned( EbxPartition partition, EbxObject reference )
	{
		if ( _currentWorld.GetArray( "EventConnections" ).Select( Deref )
			.Any( c => c is not null && EventId( c, "TargetEvent" ) == UnspawnEvent && ReferenceEquals( Find( c["Target"] ), reference ) ) ) return;
		_spawnObjects.Remove( reference );
		_spawnGuids.Remove( (partition.FileGuid, reference.InstanceGuid) );
	}
}
