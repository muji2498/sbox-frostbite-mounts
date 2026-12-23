using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Levels;

/// <summary>
/// What the level's logic switches off in the game mode the level is read for: a prefab placed for every mode of a kind,
/// with parts only some of them use. Bools are followed back across prefabs and layers to the setting naming the modes.
/// </summary>
public sealed partial class LevelReader
{
	// The worlds read at each path (the level's own layers share one), and the connections into other partitions by the object they reach.
	readonly Dictionary<string, List<EbxObject>> _worldsAt = new();
	readonly Dictionary<Guid, List<(EbxObject Connection, string Path, EbxObject World)>> _outsideFeeds = new();
	readonly Dictionary<string, bool> _offInMode = new();
	bool _modeAsked;

	void KeepWorld( EbxObject world )
	{
		if ( !_worldsAt.TryGetValue( _path, out var at ) ) _worldsAt[_path] = at = new();
		if ( !at.Contains( world, ReferenceEqualityComparer.Instance ) ) at.Add( world );
	}

	void KeepOutsideFeed( EbxObject connection, Guid target, EbxObject world )
	{
		if ( !_outsideFeeds.TryGetValue( target, out var list ) ) _outsideFeeds[target] = list = new();
		list.Add( (connection, _path, world) );
	}

	// Whether the mode leaves what's at a path, or a prefab it's placed in, switched off.
	bool OffInMode( string path )
	{
		if ( path.Length == 0 || _gameMode is null ) return false;
		if ( _offInMode.TryGetValue( path, out var off ) ) return off;
		int cut = path.LastIndexOf( '/' );
		_modeAsked = false;
		off = Given( path[..cut], path[(cut + 1)..], EnabledField, 0 ) == false && _modeAsked;
		return _offInMode[path] = off || OffInMode( path[..cut] );
	}

	// The worlds at a path, a prefab's that isn't read for things to place found by its reference.
	List<EbxObject> WorldsAt( string path )
	{
		if ( _worldsAt.TryGetValue( path, out var at ) ) return at;
		_worldsAt[path] = at = new();
		int cut = path.LastIndexOf( '/' );
		if ( cut < 0 ) return at;
		foreach ( var outer in WorldsAt( path[..cut] ) )
			if ( ObjectAt( outer, path[(cut + 1)..] ) is { } reference && Resolve( reference["Blueprint"] )?.Root is { } root )
			{
				at.Add( root );
				break;
			}
		return at;
	}

	EbxObject ObjectAt( EbxObject world, string id ) => world.GetArray( "Objects" ).Select( Deref ).FirstOrDefault( o => o is not null && IdOf( o ) == id );

	// The bool passed into a field of an object, from its own world or another partition; null where none is known.
	bool? Given( string path, string id, int field, int depth )
	{
		foreach ( var world in WorldsAt( path ) )
			foreach ( var c in world.GetArray( "PropertyConnections" ).Select( Deref ) )
				if ( c is not null && ToInt( c["TargetFieldId"] ) == field && Deref( c["Target"] ) is { } target && IdOf( target ) == id )
					return StartValue( path, world, c["Source"], ToInt( c["SourceFieldId"] ), depth + 1 );
		if ( Guid.TryParseExact( id, "N", out var guid ) && _outsideFeeds.TryGetValue( guid, out var feeds ) )
			foreach ( var (c, from, world) in feeds )
				if ( ToInt( c["TargetFieldId"] ) == field ) return StartValue( from, world, c["Source"], ToInt( c["SourceFieldId"] ), depth + 1 );
		return null;
	}

	// A bool property's value as the mode starts; null where more than the mode and the level's own values decide it.
	bool? StartValue( string path, EbxObject world, object end, int field, int depth )
	{
		if ( depth > 24 ) return null;
		if ( end is EbxPointer { External: { } x } )
		{
			if ( !_partitionPlace.TryGetValue( x.FileGuid, out var place ) ) return null;
			(path, world) = (place.Path, place.Root);
		}
		if ( Find( end ) is not { } o ) return null;
		if ( ReferenceEquals( o, Deref( world["Interface"] ) ) )
		{
			int cut = path.LastIndexOf( '/' );
			if ( cut >= 0 && Given( path[..cut], path[(cut + 1)..], field, depth ) is { } given ) return given;
			var own = o.GetArray( "Fields" ).Select( Deref ).FirstOrDefault( f => f is not null && ToInt( f["Id"] ) == field )?["Value"] as string;
			return bool.TryParse( own?.Split( ' ' )[^1], out var set ) ? set : null;
		}

		var id = IdOf( o );
		bool?[] Inputs() => Enumerable.Range( 1, Math.Max( 1, ToInt( o["InputCount"] ) ) ).Select( n => Given( path, id, FieldHash( $"In{n}" ), depth ) ).ToArray();
		switch ( o.Type )
		{
			case "InclusionSettingEntityData" when "GameMode".Equals( o["Setting"] as string, StringComparison.OrdinalIgnoreCase ):
				_modeAsked = true;
				return o.GetArray( "Settings" ).OfType<string>().Any( m => m.Equals( _gameMode, StringComparison.OrdinalIgnoreCase ) );
			// A server's setting, left as it is.
			case "SettingEntityData": return false;
			case "NotEntityData": return !Given( path, id, InField, depth );
			case "CompareBoolEntityData": return Given( path, id, CompareBoolField, depth );
			case "AndEntityData":
				var all = Inputs();
				return all.Contains( false ) ? false : all.Contains( null ) ? null : true;
			case "OrEntityData":
				var any = Inputs();
				return any.Contains( true ) ? true : any.Contains( null ) ? null : false;
			case "BoolEntityData":
			case "SyncedBoolEntityData":
				return Given( path, id, InField, depth ) ?? SetAtStart( path, world, o, depth ) ?? (o["In"] ?? o["DefaultValue"]) is true;
		}
		// What a prefab gives out through its interface.
		if ( !o.Type.EndsWith( "ReferenceObjectData", StringComparison.Ordinal ) ) return null;
		foreach ( var inner in WorldsAt( $"{path}/{id}" ) )
			foreach ( var c in inner.GetArray( "PropertyConnections" ).Select( Deref ) )
				if ( c is not null && ToInt( c["TargetFieldId"] ) == field && Deref( c["Target"] ) is { } target && ReferenceEquals( target, Deref( inner["Interface"] ) ) )
					return StartValue( $"{path}/{id}", inner, c["Source"], ToInt( c["SourceFieldId"] ), depth + 1 );
		return null;
	}

	// What the comparisons whose outcome is known set a bool to.
	bool? SetAtStart( string path, EbxObject world, EbxObject target, int depth )
	{
		foreach ( var c in world.GetArray( "EventConnections" ).Select( Deref ) )
		{
			if ( c is null || !ReferenceEquals( Deref( c["Target"] ), target ) || Deref( c["Source"] ) is not { Type: "CompareBoolEntityData" } ) continue;
			int fired = EventId( c, "SourceEvent" ), sets = EventId( c, "TargetEvent" );
			if ( fired is not (OnTrueEvent or OnFalseEvent) || sets is not (SetTrue or SetFalse) ) continue;
			if ( StartValue( path, world, c["Source"], BoolOutField, depth + 1 ) is { } outcome && outcome == (fired == OnTrueEvent) ) return sets == SetTrue;
		}
		return null;
	}
}
