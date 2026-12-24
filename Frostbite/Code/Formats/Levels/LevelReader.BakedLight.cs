using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Levels;

/// <summary>
/// Light Enlighten baked for a level: Light is the asset that holds it, Scene the one that says where in the level it goes.
/// </summary>
public readonly record struct LevelBakedLight( string Light, string Scene, int Priority );

/// <summary>
/// A room that reflects itself: a box, its matrix taking a cube one metre wide round the origin to it. What it reflects is
/// a cubemap taken from its middle, its light multiplied by the scale; it fades in over some metres.
/// </summary>
public readonly record struct LevelReflection( Matrix Box, string Cubemap, float Scale, float Fade );

/// <summary>
/// The light baked for the level.
/// </summary>
public sealed partial class LevelReader
{
	readonly List<LevelBakedLight> _bakedLights = new();
	readonly HashSet<string> _lightScenes = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// The light baked for what loads with the level, the highest priority first. A level can name another platform's too,
	/// whose scene isn't among those it loads.
	/// </summary>
	public IReadOnlyList<LevelBakedLight> BakedLights
	{
		get
		{
			var loaded = _bakedLights.Where( b => _lightScenes.Contains( b.Scene ) ).ToList();
			return (loaded.Count > 0 ? loaded : _bakedLights).OrderByDescending( b => b.Priority ).ToList();
		}
	}

	void ReadBakedLight( EbxObject o )
	{
		if ( o.Get( "Enable", true ) && NameOf( o["EnlightenData"] ) is { } light && NameOf( o["DynamicEnlightenData"] ) is { } scene )
			_bakedLights.Add( new LevelBakedLight( light, scene, ToInt( o["Priority"] ) ) );
	}

	// The rooms with reflections of their own in the order the level loads them, with how wide each one's cubemap is and the
	// layer it's in.
	readonly List<(LevelReflection Room, int Width, Guid Layer, bool Shown)> _reflections = new();

	void ReadReflection( EbxPartition partition, EbxObject o, Matrix parent )
	{
		if ( o.GetObject( "Transform" ) is { } box )
			_reflections.Add( (new LevelReflection( ToMatrix( box ) * parent, null, o.Get( "Scale", 1f ), o.Get( "FadeDistance", 0f ) ),
				ToInt( o["Resolution"] ), partition.FileGuid, o.Get( "Enable", true )) );
	}

	/// <summary>
	/// The rooms that reflect themselves, with what each reflects. The cubemaps are listed with the baked light in the order the
	/// level loads its rooms, without saying whose each is: where the two lists differ, a layer's rooms are known by how
	/// wide their cubemaps are, if they come one after another in just one place.
	/// </summary>
	public IReadOnlyList<LevelReflection> ReadReflections()
	{
		if ( _db.Formats.BakedLight is not { } reader || _reflections.Count == 0 ) return Array.Empty<LevelReflection>();
		var cubemaps = new string[_reflections.Count];
		foreach ( var light in BakedLights )
		{
			var names = reader.ReadReflections( _db, light );
			var widths = names.Select( n => n is not null && _db.Res.TryGetValue( n, out var res ) ? _db.ReadTexture( res ).Width : 0 ).ToList();
			if ( widths.SequenceEqual( _reflections.Select( r => r.Width ) ) )
			{
				for ( int i = 0; i < cubemaps.Length; i++ ) cubemaps[i] ??= names[i];
				continue;
			}
			for ( int from = 0, to; from < _reflections.Count; from = to )
			{
				for ( to = from + 1; to < _reflections.Count && _reflections[to].Layer == _reflections[from].Layer; ) to++;
				var layer = _reflections.GetRange( from, to - from ).Select( r => r.Width ).ToList();
				var places = Enumerable.Range( 0, Math.Max( 0, widths.Count - layer.Count + 1 ) ).Where( p => widths.GetRange( p, layer.Count ).SequenceEqual( layer ) ).Take( 2 ).ToList();
				if ( places.Count != 1 ) continue;
				for ( int i = from; i < to; i++ ) cubemaps[i] ??= names[places[0] + i - from];
			}
		}
		return _reflections.Select( ( r, i ) => (r.Shown, Room: r.Room with { Cubemap = cubemaps[i] }) ).Where( r => r.Shown && r.Room.Cubemap is not null ).Select( r => r.Room ).ToList();
	}

	string NameOf( object reference ) => reference is EbxPointer { External: { } x } ? _db.ResolveFileGuid( x.FileGuid, "" ) : null;

	/// <summary>
	/// The probes of the light baked for the level, null without any. The parts of a campaign level can each have light of
	/// their own: where two reach, the one with the higher priority counts.
	/// </summary>
	public BakedProbes ReadBakedProbes()
	{
		if ( _db.Formats.BakedLight is not { } reader ) return null;
		var grids = BakedLights.SelectMany( b => reader.ReadProbes( _db, b ) ).ToList();
		return grids.Count > 0 ? new BakedProbes( grids ) : null;
	}

	/// <summary>The lightmaps of the light baked for the level, those that count over others first.</summary>
	public IReadOnlyList<LevelLightmap> ReadLightmaps() =>
		_db.Formats.BakedLight is { } reader ? BakedLights.Select( b => reader.ReadLightmap( _db, b ) ).Where( l => l is { Count: > 0 } ).ToList() : Array.Empty<LevelLightmap>();
}
