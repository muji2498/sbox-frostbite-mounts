using System;
using System.Collections.Generic;
using Frostbite.Ebx;

namespace Frostbite.Levels;

/// <summary>
/// What isn't there as a level starts, waiting for the logic to spawn it.
/// </summary>
public sealed partial class LevelReader
{
	readonly HashSet<EbxObject> _waits = new( ReferenceEqualityComparer.Instance );
	readonly HashSet<(Guid File, Guid Instance)> _waitGuids = new();

	void KeepWait( EbxObject connection )
	{
		if ( !_db.Conventions.SpawnsWait ) return;
		if ( connection["Target"] is EbxPointer { External: { } x } ) _waitGuids.Add( (x.FileGuid, x.ClassGuid) );
		else if ( Deref( connection["Target"] ) is { } target ) _waits.Add( target );
	}

	// A sub world streams in, whatever has it do so.
	bool Waits( EbxPartition partition, EbxObject o ) => o.Type != "SubWorldReferenceObjectData"
		&& (_waits.Contains( o ) || o.InstanceGuid != Guid.Empty && _waitGuids.Contains( (partition.FileGuid, o.InstanceGuid) ));
}
