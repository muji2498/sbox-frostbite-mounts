using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Levels;


public sealed record LevelFade( string Environment, LevelEnvironment Look, IReadOnlyList<(int Timeline, int Track)> Sources );

public sealed partial class LevelReader
{
	public List<LevelFade> Fades { get; } = new();

	static readonly int VisibilityField = FieldHash( "Visibility" );
	readonly List<(object Source, int SourceField, object Target, int TargetField, string Path, Matrix Parent)> _fadeProps = new();

	void KeepFadeConnections( EbxObject world, Matrix parent )
	{
		foreach ( var c in world.GetArray( "PropertyConnections" ).Select( Deref ) )
		{
			if ( c is null ) continue;
			var target = c["Target"];
			// Another partition's end is looked at as the fades are resolved.
			if ( Deref( target ) is { } t && t.Type is not ("FloatHubEntityData" or "VisualEnvironmentReferenceObjectData") ) continue;
			_fadeProps.Add( (c["Source"], ToInt( c["SourceFieldId"] ), target, ToInt( c["TargetFieldId"] ), _path, parent) );
		}
	}

	(EbxObject Object, string Path)? Locate( object value, string path )
	{
		if ( Deref( value ) is { } o ) return (o, path);
		if ( value is not EbxPointer { External: { } x } || !_partitionPlace.TryGetValue( x.FileGuid, out var place ) ) return null;
		var found = Resolve( value )?.Objects.FirstOrDefault( p => p.InstanceGuid == x.ClassGuid );
		return found is null ? null : (found, place.Path);
	}

	// Follows the connections from each environment's visibility back through float hubs to sequences' tracks.
	void ResolveFades( IReadOnlyList<EbxPartition> steady )
	{
		var into = new Dictionary<EbxObject, List<((EbxObject Object, string Path) Source, int Field, int TargetField)>>( ReferenceEqualityComparer.Instance );
		foreach ( var (source, sf, target, tf, path, _) in _fadeProps )
		{
			if ( Locate( target, path ) is not { } t || t.Object.Type is not ("FloatHubEntityData" or "VisualEnvironmentReferenceObjectData") ) continue;
			if ( Locate( source, path ) is not { } s ) continue;
			(into.TryGetValue( t.Object, out var list ) ? list : into[t.Object] = new()).Add( (s, sf, tf) );
		}

		void Add( EbxObject o, string path, int field, List<(int, int)> sources, int depth )
		{
			if ( o.Type is "SequenceEntityData" or "SyncedSequenceEntityData" )
			{
				int timeline = TimelineOf( o, path );
				int track = Timelines[timeline].Floats?.ToList().FindIndex( f => f.Id == field ) ?? -1;
				if ( track >= 0 && !sources.Contains( (timeline, track) ) ) sources.Add( (timeline, track) );
			}
			else if ( o.Type == "FloatHubEntityData" && depth < 4 && into.TryGetValue( o, out var inputs ) )
				// In the hub's input order: its first is what shows before anything plays.
				foreach ( var (s, f, _) in inputs.OrderBy( i => i.TargetField ) ) Add( s.Object, s.Path, f, sources, depth + 1 );
		}

		foreach ( var (environment, inputs) in into )
		{
			if ( environment.Type != "VisualEnvironmentReferenceObjectData" ) continue;
			var sources = new List<(int, int)>();
			foreach ( var (s, f, tf) in inputs )
				if ( tf == VisibilityField ) Add( s.Object, s.Path, f, sources, 0 );
				if ( sources.Count == 0 || Resolve( environment["Blueprint"] ) is not { Root.Type: "VisualEnvironmentBlueprint" } blueprint ) continue;
			if ( LevelEnvironment.With( _db, steady, blueprint ) is not { } look ) continue;
			Fades.Add( new LevelFade( blueprint.Root["Name"] as string, look, sources ) );
		}
	}
}
