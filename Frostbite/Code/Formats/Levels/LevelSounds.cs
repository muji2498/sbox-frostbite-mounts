using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Levels;

public sealed record LevelSpotSound( string Sound, Vector3 Position );

public sealed record LevelSoundArea( string Sound, float FadeWidth, List<(Vector3[] Outline, float Height)> Shapes );

/// <summary>
/// A level's ambient sound.
/// </summary>
public sealed partial class LevelReader
{
	public List<LevelSpotSound> SpotSounds { get; } = new();
	public List<LevelSoundArea> SoundAreas { get; } = new();

	readonly Dictionary<(Guid File, Guid Instance), (EbxObject Object, Matrix World)> _soundObjects = new();
	readonly List<((Guid, Guid) Source, (Guid, Guid) Target, bool Link)> _connections = new();

	static (Guid, Guid)? KeyOf( EbxPartition partition, object pointer ) => pointer switch
	{
		EbxPointer { Internal: { } i } => (partition.FileGuid, i.InstanceGuid),
		EbxPointer { External: { } e } => (e.FileGuid, e.ClassGuid),
		_ => null,
	};

	readonly Dictionary<Guid, Matrix> _layerWorld = new();

	void KeepForSound( EbxPartition partition, EbxObject o, Matrix parent )
	{
		_soundObjects[(partition.FileGuid, o.InstanceGuid)] = (o, parent);
		_layerWorld.TryAdd( partition.FileGuid, parent );
	}

	// An area's outlines aren't in their layer's Objects; only connections point at them.
	(EbxObject Object, Matrix World)? FindForSound( (Guid File, Guid Instance) key )
	{
		if ( _soundObjects.TryGetValue( key, out var known ) ) return known;
		var partition = Resolve( new EbxPointer { External = new EbxImport( key.File, key.Instance ) } );
		var o = partition?.Objects.FirstOrDefault( x => x.InstanceGuid == key.Instance );
		if ( o is null ) return null;
		return _soundObjects[key] = (o, _layerWorld.GetValueOrDefault( key.File, Matrix.Identity ));
	}

	readonly HashSet<(Guid, Guid)> _driven = new();

	void ReadConnections( EbxPartition partition, EbxObject world )
	{
		foreach ( var field in new[] { "PropertyConnections", "EventConnections" } )
			foreach ( var c in world.GetArray( field ).Select( Deref ) )
				if ( c is not null && KeyOf( partition, c["Target"] ) is { } driven ) _driven.Add( driven );
		foreach ( var (field, link) in new[] { ("LinkConnections", true), ("PropertyConnections", false) } )
			foreach ( var c in world.GetArray( field ).Select( Deref ) )
				if ( c is not null && KeyOf( partition, c["Source"] ) is { } source && KeyOf( partition, c["Target"] ) is { } target )
					_connections.Add( (source, target, link) );
	}

	void ResolveSounds()
	{
		var placedBy = new Dictionary<(Guid, Guid), (Guid, Guid)>();
		var shapesOf = new Dictionary<(Guid, Guid), List<(Guid, Guid)>>();
		foreach ( var (source, target, link) in _connections )
		{
			if ( !_soundObjects.TryGetValue( source, out var from ) || from.Object.Type is not ("LocatorEntityData" or "SoundAreaEntityData") ) continue;
			if ( FindForSound( target ) is not { } to ) continue;
			if ( !link && from.Object.Type == "LocatorEntityData" && to.Object.Type == "SoundEntityData" ) placedBy[target] = source;
			else if ( link && from.Object.Type == "SoundAreaEntityData" && to.Object.Type == "VolumeVectorShapeData" )
			{
				if ( !shapesOf.TryGetValue( source, out var list ) ) shapesOf[source] = list = new();
				list.Add( target );
			}
		}

		foreach ( var (key, (o, world)) in _soundObjects.ToList() )
		{
			if ( o.Type == "SoundEntityData" )
			{
				if ( !o.Get( "PlayOnCreation", false ) || !o.Get( "EnableOnCreation", true ) || SoundName( o["Sound"] ) is not { } sound ) continue;
				var transform = placedBy.TryGetValue( key, out var locator ) && _soundObjects[locator].Object.GetObject( "Transform" ) is { } lt
					? ToMatrix( lt ) * _soundObjects[locator].World
					: (o.GetObject( "Transform" ) is { } own ? ToMatrix( own ) : Matrix.Identity) * world;
				SpotSounds.Add( new LevelSpotSound( sound, transform.Translation ) );
			}
			else if ( o.Type == "SoundAreaEntityData" )
			{
				if ( !o.Get( "EnableOnCreation", true ) || SoundName( o["Sound"] ) is not { } sound || !shapesOf.TryGetValue( key, out var shapeKeys ) ) continue;
				var shapes = new List<(Vector3[], float)>();
				foreach ( var shapeKey in shapeKeys )
				{
					var (shape, shapeWorld) = _soundObjects[shapeKey];
					var points = shape.GetArray( "Points" ).Select( Deref ).Where( p => p is not null )
						.Select( p => shapeWorld.Transform( new Vector3( Convert.ToSingle( p["x"] ), Convert.ToSingle( p["y"] ), Convert.ToSingle( p["z"] ) ) ) ).ToArray();
					if ( points.Length >= 3 ) shapes.Add( (points, Convert.ToSingle( shape["Height"] ?? 0f )) );
				}
				if ( shapes.Count > 0 ) SoundAreas.Add( new LevelSoundArea( sound, Convert.ToSingle( o["FadeWidth"] ?? 1f ), shapes ) );
			}
		}
	}

	string SoundName( object pointer ) => pointer is EbxPointer { External: { } e } ? _db.ResolveFileGuid( e.FileGuid, "" ) : null;
}
