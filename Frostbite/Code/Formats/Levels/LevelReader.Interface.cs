using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Frostbite.Ebx;

namespace Frostbite.Levels;

/// <summary>
/// A prefab instance's interface values, and the logic that reaches through prefab interfaces: prompts and teleport areas.
/// </summary>
public sealed partial class LevelReader
{
	const int TeleportSourceArea = 1522445615, TeleportTargetArea = 328755555;

	// The values of the interface of the world being read: its own defaults, then what its instance was given.
	Dictionary<int, string> _fieldValues = new();
	Dictionary<int, string> _nextValues;
	readonly Dictionary<EbxObject, Dictionary<int, string>> _refValues = new( ReferenceEqualityComparer.Instance );
	// Values passed into prefabs another partition places: a sub world's into its layers', say.
	readonly Dictionary<(Guid File, Guid Instance), Dictionary<int, string>> _externalValues = new();
	// References an interface value places (an elevator's far cab, say), for the instance being read.
	readonly Dictionary<EbxObject, Matrix> _placedBy = new( ReferenceEqualityComparer.Instance );
	EbxObject _logicWorld;

	Dictionary<int, string> ReadInterfaceValues( EbxObject world, Matrix parent )
	{
		var outer = _fieldValues;
		var values = new Dictionary<int, string>();
		var iface = Deref( world["Interface"] );
		foreach ( var field in iface?.GetArray( "Fields" ).Select( Deref ) ?? Enumerable.Empty<EbxObject>() )
			if ( field?["Value"] is string { Length: > 0 } value ) values[ToInt( field["Id"] )] = value;
		if ( _nextValues is not null )
			foreach ( var (id, value) in _nextValues )
				if ( value is null ) values.Remove( id );
				else values[id] = value;
		_nextValues = null;
		_fieldValues = values;

		var properties = world.GetArray( "PropertyConnections" ).Select( Deref ).Where( c => c is not null ).ToList();
		// Bools the logic sets here: a reference they switch follows them, what they're passed into a prefab as takes their start value.
		var set = world.GetArray( "EventConnections" ).Select( Deref ).Where( c => c is not null && EventId( c, "TargetEvent" ) is SetTrue or SetFalse )
			.Select( c => Deref( c["Target"] ) ).Where( t => t is not null ).ToHashSet( ReferenceEqualityComparer.Instance );
		foreach ( var c in properties )
		{
			if ( c["Target"] is EbxPointer { External: { } outside } ) KeepOutsideFeed( c, outside.ClassGuid, world );
			if ( c["Target"] is EbxPointer { External: { } x } && ReferenceEquals( Deref( c["Source"] ), iface ) && values.TryGetValue( ToInt( c["SourceFieldId"] ), out var passed ) )
			{
				if ( !_externalValues.TryGetValue( (x.FileGuid, x.ClassGuid), out var into ) ) _externalValues[(x.FileGuid, x.ClassGuid)] = into = new();
				into[ToInt( c["TargetFieldId"] )] = passed;
				continue;
			}
			if ( Deref( c["Target"] ) is not { } target || !IsReference( target ) ) continue;
			int field = ToInt( c["TargetFieldId"] );
			bool fromInterface = ReferenceEquals( Deref( c["Source"] ), iface );
			if ( field == EnabledField )
			{
				_disabledAtStart.Remove( target );
				if ( SetBool( properties, set, c["Source"], false ) is { } driven )
				{
					string key = KeyOf( driven.Bool, iface, _path, parent );
					var sw = new LevelSwitch( -1, 0, _nodeOf[key], driven.Invert );
					int index = Switches.IndexOf( sw );
					if ( index < 0 ) { Switches.Add( sw ); index = Switches.Count - 1; }
					if ( !_refBindings.TryGetValue( target, out var bindings ) ) _refBindings[target] = bindings = new();
					bindings[EnabledField] = index;
				}
				else if ( BoolAt( properties, iface, c["Source"], ToInt( c["SourceFieldId"] ), 0 ) == false ) _disabledAtStart.Add( target );
				continue;
			}
			if ( field == BlueprintTransformField )
			{
				if ( !fromInterface ) continue;
				if ( values.TryGetValue( ToInt( c["SourceFieldId"] ), out var at ) && ParseTransform( at ) is { } placed ) _placedBy[target] = placed;
				else _placedBy.Remove( target );
				continue;
			}
			// Null where it isn't known: what the logic wires in hides the prefab's own default.
			string value = fromInterface ? values.GetValueOrDefault( ToInt( c["SourceFieldId"] ) )
				: Deref( c["Source"] ) is { Type: "StringEntityData" } text ? text["DefaultString"] as string
				: BoolAt( properties, iface, c["Source"], ToInt( c["SourceFieldId"] ), 0 ) is { } known ? (known ? "True" : "False") : null;
			if ( !_refValues.TryGetValue( target, out var map ) ) _refValues[target] = map = new();
			map[field] = value;
		}
		return outer;
	}

	const int InField = 5862146, HubSelectorField = 858290427;

	// References a constant bool switches off as the level starts: one of a door's two looks, say.
	readonly HashSet<EbxObject> _disabledAtStart = new( ReferenceEqualityComparer.Instance );

	// The bool the logic sets that a property follows, straight or through nots.
	(EbxObject Bool, bool Invert)? SetBool( List<EbxObject> properties, HashSet<object> set, object source, bool invert, int depth = 0 )
	{
		if ( depth > 8 || Deref( source ) is not { } o ) return null;
		if ( set.Contains( o ) && o.Type is "BoolEntityData" or "SyncedBoolEntityData" ) return (o, invert);
		if ( o.Type is not ("NotEntityData" or "BoolEntityData" or "SyncedBoolEntityData") || Feed( properties, o, InField ) is not { } feed ) return null;
		return SetBool( properties, set, feed["Source"], invert ^ o.Type == "NotEntityData", depth + 1 );
	}

	static EbxObject Feed( List<EbxObject> properties, EbxObject target, int field ) =>
		properties.FirstOrDefault( c => ReferenceEquals( Deref( c["Target"] ), target ) && ToInt( c["TargetFieldId"] ) == field );

	// A bool property's value as the level starts, where it follows from bools, nots, hubs and interface values; null where it doesn't.
	bool? BoolAt( List<EbxObject> properties, EbxObject iface, object source, int field, int depth )
	{
		if ( depth > 8 || Deref( source ) is not { } o ) return null;
		if ( iface is not null && ReferenceEquals( o, iface ) )
			return _fieldValues.TryGetValue( field, out var value ) && bool.TryParse( value?.Split( ' ' )[^1], out var b ) ? b : null;
		EbxObject feed;
		switch ( o.Type )
		{
			case "BoolEntityData":
			case "SyncedBoolEntityData":
				feed = Feed( properties, o, InField );
				return feed is not null ? BoolAt( properties, iface, feed["Source"], ToInt( feed["SourceFieldId"] ), depth + 1 ) : (o["In"] ?? o["DefaultValue"]) is true;

			case "NotEntityData":
				feed = Feed( properties, o, InField );
				return feed is null ? null : !BoolAt( properties, iface, feed["Source"], ToInt( feed["SourceFieldId"] ), depth + 1 );

			case "BoolHubEntityData":
				// Out is input In{n}, n the selector: an int at its default when it starts.
				feed = Feed( properties, o, HubSelectorField );
				int selected = feed is null ? 0 : Deref( feed["Source"] ) is { Type: "IntEntityData" } counter ? ToInt( counter["DefaultValue"] ) : -1;
				if ( selected < 0 || Feed( properties, o, FieldHash( $"In{selected}" ) ) is not { } input ) return null;
				return BoolAt( properties, iface, input["Source"], ToInt( input["SourceFieldId"] ), depth + 1 );
		}
		return null;
	}

	static readonly Regex Number = new( @"-?\d+(\.\d+)?(e-?\d+)?", RegexOptions.IgnoreCase );

	// "LinearTransform ((right),(up),(forward),(trans))"
	static Matrix? ParseTransform( string value )
	{
		if ( !value.StartsWith( "LinearTransform", StringComparison.Ordinal ) ) return null;
		var n = Number.Matches( value ).Select( m => float.Parse( m.Value, CultureInfo.InvariantCulture ) ).ToArray();
		if ( n.Length != 12 ) return null;
		return new Matrix( n[0], n[1], n[2], 0, n[3], n[4], n[5], 0, n[6], n[7], n[8], 0, n[9], n[10], n[11], 1 );
	}

	// A door's prompt sets the door's bool: the door is read as a door, not as logic.
	bool IsDoorPrompt( EbxObject interaction ) =>
		_logicWorld?.GetArray( "EventConnections" ).Select( Deref ).Any( c => c is not null && ReferenceEquals( Deref( c["Source"] ), interaction )
			&& EventId( c, "SourceEvent" ) == OnInteraction && EventId( c, "TargetEvent" ) is SetTrue or SetFalse ) ?? false;

	LevelLogicNode TeleportOf( EbxObject teleport, Matrix parent )
	{
		if ( AreaOf( teleport, TeleportSourceArea, parent ) is not { } from || AreaOf( teleport, TeleportTargetArea, parent ) is not { } to ) return null;
		return new LevelLogicNode( LevelLogicKind.Teleport, Transform: from.World, Target: to.World, Extents: from.Extents );
	}

	// The box a teleport area's link names: an OBB in this world, or one a placed prefab links out through its interface.
	(Matrix World, Vector3 Extents)? AreaOf( EbxObject teleport, int field, Matrix parent )
	{
		foreach ( var c in _logicWorld?.GetArray( "LinkConnections" ).Select( Deref ) ?? Enumerable.Empty<EbxObject>() )
		{
			if ( c is null || !ReferenceEquals( Deref( c["Source"] ), teleport ) || ToInt( c["SourceFieldId"] ) != field || Deref( c["Target"] ) is not { } target ) continue;
			if ( target.Type == "OBBData" ) return Box( target, parent );
			if ( !IsReference( target ) || Resolve( target["Blueprint"] )?.Root is not { } blueprint ) continue;
			var iface = Deref( blueprint["Interface"] );
			int inner = ToInt( c["TargetFieldId"] );
			foreach ( var link in blueprint.GetArray( "LinkConnections" ).Select( Deref ) )
				if ( link is not null && ReferenceEquals( Deref( link["Source"] ), iface ) && ToInt( link["SourceFieldId"] ) == inner
					&& Deref( link["Target"] ) is { Type: "OBBData" } obb )
					return Box( obb, PlacementOf( target ) * parent );
		}
		return null;
	}

	static (Matrix, Vector3) Box( EbxObject obb, Matrix parent )
	{
		var at = obb.GetObject( "Transform" ) is { } lt ? ToMatrix( lt ) : Matrix.Identity;
		var e = obb.GetObject( "HalfExtents" );
		return (at * parent, e is null ? Vector3.One : new Vector3( e.Get( "x", 1f ), e.Get( "y", 1f ), e.Get( "z", 1f ) ));
	}

	// A sound plays where its Transform puts it; one a prefab instance feeds (a lift cab's speaker, say) plays at that instance.
	Matrix SoundPlace( EbxObject sound, Matrix parent )
	{
		var own = sound.GetObject( "Transform" ) is { } lt ? ToMatrix( lt ) : Matrix.Identity;
		foreach ( var c in _logicWorld?.GetArray( "PropertyConnections" ).Select( Deref ) ?? Enumerable.Empty<EbxObject>() )
			if ( c is not null && ReferenceEquals( Deref( c["Target"] ), sound ) && ToInt( c["TargetFieldId"] ) == FieldHash( "Transform" )
				&& Deref( c["Source"] ) is { Type: "ReferenceObjectData" or "SpatialReferenceObjectData" or "LogicReferenceObjectData" } reference )
				return own * PlacementOf( reference ) * parent;
		return own * parent;
	}
}
