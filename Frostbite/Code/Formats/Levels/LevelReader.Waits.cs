using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Levels;

/// <summary>
/// What isn't there as a level starts, waiting for the logic to spawn it.
/// </summary>
public sealed partial class LevelReader
{
	readonly HashSet<EbxObject> _waits = new( ReferenceEqualityComparer.Instance );
	readonly HashSet<(Guid File, Guid Instance)> _waitGuids = new();
	HashSet<EbxObject> _spawnedAtStart = new( ReferenceEqualityComparer.Instance );
	HashSet<(Guid File, Guid Instance)> _spawnedAtStartGuids = new();

	void KeepWait( EbxObject connection )
	{
		if ( !_db.Conventions.SpawnsWait ) return;
		bool atStart = SpawnedAtStart( connection );
		if ( connection["Target"] is EbxPointer { External: { } x } )
			(atStart ? _spawnedAtStartGuids : _waitGuids).Add( (x.FileGuid, x.ClassGuid) );
		else if ( Deref( connection["Target"] ) is { } target )
			(atStart ? _spawnedAtStart : _waits).Add( target );
	}

	bool SpawnedAtStart( EbxObject connection )
	{
		if ( Deref( connection["Source"] ) is not { Type: "CompareBoolEntityData" } cmp || !cmp.Get( "TriggerOnStart", false ) )
			return false;

		bool? value = null;
		if ( _currentWorld is { } world )
		{
			var properties = world.GetArray( "PropertyConnections" ).Select( Deref ).Where( c => c is not null ).ToList();
			var iface = Deref( world["Interface"] );
			if ( Feed( properties, cmp, CompareBoolField ) is { } feed )
				value = BoolAt( properties, iface, feed["Source"], ToInt( feed["SourceFieldId"] ), 0 );
		}
		bool active = value ?? cmp.Get( "Bool", false );
		return EventId( connection, "SourceEvent" ) == (active ? OnTrueEvent : OnFalseEvent);
	}

	// A sub world streams in, whatever has it do so.
	bool Waits( EbxPartition partition, EbxObject o ) => o.Type != "SubWorldReferenceObjectData"
		&& !_spawnedAtStart.Contains( o )
		&& !(o.InstanceGuid != Guid.Empty && _spawnedAtStartGuids.Contains( (partition.FileGuid, o.InstanceGuid) ))
		&& (_waits.Contains( o ) || o.InstanceGuid != Guid.Empty && _waitGuids.Contains( (partition.FileGuid, o.InstanceGuid) ));
}
