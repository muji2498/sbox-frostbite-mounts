using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Levels;

// Inside the namespace so these win over s&box's global vector types.

/// <summary>
/// A level's combat areas.
/// </summary>
public static class LevelCombatAreas
{
	// Every game mode's combat areas as outlines in world space (metres, flat in x and z).
	public static List<Vector3[]> Read( AssetDatabase db, string levelName )
	{
		var areas = new List<Vector3[]>();
		var found = new HashSet<EbxObject>();
		var leads = new Dictionary<(string, int), bool>();
		foreach ( var mode in LevelReader.GameModes( db, levelName ).Distinct( StringComparer.OrdinalIgnoreCase ) )
		{
			var name = $"{levelName[..(levelName.LastIndexOf( '/' ) + 1)]}{mode}".ToLowerInvariant();
			if ( !db.Ebx.ContainsKey( name ) || db.GetPartition( name ) is not { } world ) continue;
			foreach ( var link in Connections( world ) )
			{
				if ( Resolve( db, world, link["Target"] ) is not { Type: "VolumeVectorShapeData" } shape || found.Contains( shape ) ) continue;
				if ( Resolve( db, world, link["Source"] )?["Blueprint"] is not EbxPointer { External: { } blueprint } ) continue;
				if ( db.ResolveFileGuid( blueprint.FileGuid, "" ) is not { } prefab || !Leads( db, prefab, Id( link["SourceFieldId"] ), leads, 0 ) ) continue;
				var points = shape.GetArray( "Points" ).Select( EbxObject.From ).Where( p => p is not null )
					.Select( p => new Vector3( F( p["x"] ), F( p["y"] ), F( p["z"] ) ) ).ToArray();
				if ( points.Length < 3 ) continue;
				found.Add( shape );
				areas.Add( points );
			}
		}
		return areas;
	}

	static bool Leads( AssetDatabase db, string prefab, int field, Dictionary<(string, int), bool> memo, int depth )
	{
		if ( memo.TryGetValue( (prefab, field), out var known ) ) return known;
		memo[(prefab, field)] = false;
		if ( depth > 8 || !db.Ebx.ContainsKey( prefab ) || db.GetPartition( prefab ) is not { } p ) return false;
		bool leads = false;
		foreach ( var link in Connections( p ) )
		{
			if ( Id( link["TargetFieldId"] ) != field || Resolve( db, p, link["Target"] ) is not { Type: "InterfaceDescriptorData" } ) continue;
			var source = Resolve( db, p, link["Source"] );
			if ( source?.Type == "CombatAreaTriggerEntityData"
				|| source?["Blueprint"] is EbxPointer { External: { } inner } && db.ResolveFileGuid( inner.FileGuid, "" ) is { } innerName
					&& Leads( db, innerName, Id( link["SourceFieldId"] ), memo, depth + 1 ) )
			{
				leads = true;
				break;
			}
		}
		return memo[(prefab, field)] = leads;
	}

	static IEnumerable<EbxObject> Connections( EbxPartition p ) =>
		p.Objects.SelectMany( o => o.GetArray( "LinkConnections" ) ).Select( EbxObject.From ).Where( c => c is not null );

	static EbxObject Resolve( AssetDatabase db, EbxPartition p, object value ) => value switch
	{
		EbxObject o => o,
		EbxPointer { Internal: { } i } => i,
		EbxPointer { External: { } e } => db.ResolveFileGuid( e.FileGuid, "" ) is { } name && db.Ebx.ContainsKey( name )
			? db.GetPartition( name )?.Objects.FirstOrDefault( o => o.InstanceGuid == e.ClassGuid ) : null,
		_ => null,
	};

	static int Id( object value ) => value switch
	{
		int i => i,
		uint u => unchecked((int)u),
		IConvertible c => unchecked((int)c.ToInt64( null )),
		_ => 0,
	};

	static float F( object value ) => value is IConvertible c ? c.ToSingle( null ) : 0;
}
