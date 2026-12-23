using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Levels;


public sealed record LevelDoor( Matrix World, Vector3 Handle, bool StartsOpen, string OpenText, string CloseText,
	string OpenSound, string CloseSound, string Sound );

/// <summary>
/// Doors, read from their prefabs' logic.
/// </summary>
public sealed partial class LevelReader
{
	const int OnInteraction = -1447021378, SetTrue = -1541066415, SetFalse = 668205626, OnTrue = -1433512622, OnFalse = -81881639;

	public List<LevelDoor> Doors { get; } = new();
	int _door = -1;
	readonly Dictionary<EbxObject, (string Role, bool Initial)> _roles = new( ReferenceEqualityComparer.Instance );

	static int EventId( EbxObject connection, string field ) => ToInt( connection.GetObject( field )?["Id"] );

	string SoundName( EbxObject sound ) =>
		sound?["Sound"] is EbxPointer { External: { } x } ? _db.ResolveFileGuid( x.FileGuid, "" ) : null;

	int ReadDoor( EbxObject world, Matrix parent )
	{
		_roles.Clear();
		var events = world.GetArray( "EventConnections" ).Select( Deref ).Where( c => c is not null ).ToList();
		var uses = events.Where( c => EventId( c, "SourceEvent" ) == OnInteraction && Deref( c["Source"] ) is { Type: "GameInteractionEntityData" }
			&& EventId( c, "TargetEvent" ) is SetTrue or SetFalse ).ToList();
		if ( uses.Count == 0 ) return -1;

		// The bool the prompts set, and the value the open prompt gives it.
		var state = Deref( uses[0]["Target"] );
		bool? openValue = null;
		string openText = null, closeText = null;
		foreach ( var use in uses.Where( u => ReferenceEquals( Deref( u["Target"] ), state ) ) )
		{
			bool value = EventId( use, "TargetEvent" ) == SetTrue;
			var sid = Deref( use["Source"] )?["InteractionSid"] as string ?? "";
			if ( sid.Contains( "OPEN", StringComparison.OrdinalIgnoreCase ) ) { openValue = value; openText ??= sid; }
			else if ( sid.Contains( "CLOSE", StringComparison.OrdinalIgnoreCase ) ) { openValue ??= !value; closeText ??= sid; }
		}
		if ( openValue is not { } open ) return -1;

		var properties = world.GetArray( "PropertyConnections" ).Select( Deref ).Where( c => c is not null ).ToList();
		var sources = new List<EbxObject> { state };
		sources.AddRange( properties.Where( c => ReferenceEquals( Deref( c["Source"] ), state ) ).Select( c => Deref( c["Target"] ) )
			.Where( t => t?.Type == "CompareBoolEntityData" ) );
		bool initial = state.Get( "In", false );
		string openSound = null, closeSound = null, both = null;
		var soundValues = new Dictionary<string, HashSet<bool>>();
		foreach ( var c in events.Where( c => sources.Any( s => ReferenceEquals( Deref( c["Source"] ), s ) ) ) )
		{
			int e = EventId( c, "SourceEvent" );
			if ( e is not (OnTrue or OnFalse) || Deref( c["Target"] ) is not { } target ) continue;
			bool value = e == OnTrue;
			string role = value == open ? "open" : "close";
			if ( target.Type is "SequenceEntityData" or "SyncedSequenceEntityData" )
				_roles[target] = (role, value == initial);
			else if ( target.Type == "SoundEntityData" && SoundName( target ) is { } sound )
				(soundValues.TryGetValue( sound, out var set ) ? set : soundValues[sound] = new()).Add( value );
		}
		if ( _roles.Count == 0 ) return -1;
		foreach ( var (sound, values) in soundValues )
		{
			if ( values.Count == 2 ) both ??= sound;
			else if ( values.Contains( open ) ) openSound ??= sound;
			else closeSound ??= sound;
		}

		var prompt = Deref( uses.First( u => ReferenceEquals( Deref( u["Target"] ), state ) )["Source"] );
		var handle = parent.Transform( (prompt.GetObject( "Transform" ) is { } lt ? ToMatrix( lt ) : Matrix.Identity).Translation );
		Doors.Add( new LevelDoor( parent, handle, initial == open, openText, closeText, openSound, closeSound, both ) );
		return Doors.Count - 1;
	}
}
