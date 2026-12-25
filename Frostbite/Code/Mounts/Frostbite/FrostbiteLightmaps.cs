using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Frostbite.Levels;

namespace FrostbiteMounts;

/// <summary>
/// Lights a level's meshes with the lightmaps its game baked, while it's played: what bounces between them and comes from
/// the sky, in place of the flat ambient light. The sun, the lamps and everything that moves are lit as they are elsewhere.
/// Each mesh with a part of a lightmap has its place in the level's list of them as its renderer's tint, which nothing the
/// mount draws is coloured by; that way meshes alike are still drawn together.
/// </summary>
public sealed class FrostbiteLightmaps : Component
{
	/// <summary>The level: "{mount}:{level}".</summary>
	[Property] public string Key { get; set; }

	/// <summary>What the game's light is multiplied by to be the scene's.</summary>
	[Property] public float Luminance { get; set; } = 1;

	/// <summary>How many of the level's rooms have a picture of themselves to reflect.</summary>
	[Property] public int Rooms { get; set; }

	// A tint has room for this many, white aside.
	const int MostPlaces = 0xFFFFFF;

	/// <summary>
	/// A level's lightmaps, and the parts of them its meshes have, in the order they were asked for.
	/// </summary>
	internal sealed class Level( string mount, IReadOnlyList<LevelLightmap> lightmaps )
	{
		public string Mount { get; } = mount;
		public IReadOnlyList<LevelLightmap> Lightmaps { get; } = lightmaps;
		public List<(int Lightmap, LightmapPlace Place)> Places { get; } = new();
		readonly Dictionary<(int, LightmapPlace), int> _known = new();

		/// <summary>The place of a mesh's part of a lightmap in the list, added if it's not there yet; null if it has none.</summary>
		public int? Reserve( LevelMesh mesh )
		{
			for ( int i = 0; i < Lightmaps.Count; i++ )
			{
				if ( Lightmaps[i].PlaceOf( mesh.Mesh, mesh.Transform ) is not { } part ) continue;
				if ( _known.TryGetValue( (i, part), out int place ) ) return place;
				if ( Places.Count >= MostPlaces ) return null;
				_known[(i, part)] = place = Places.Count;
				Places.Add( (i, part) );
				return place;
			}
			return null;
		}

		/// <summary>Gives the renderers of a placed mesh its part of a lightmap, if it has one.</summary>
		public void Light( GameObject go, LevelMesh mesh )
		{
			if ( Reserve( mesh ) is not { } place ) return;
			var tint = new Color32( (byte)(place >> 16), (byte)(place >> 8), (byte)place );
			foreach ( var renderer in go.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) ) renderer.Tint = tint;
		}
	}

	// Baked light isn't serialised, so a copy of the level scene finds it by its key.
	static readonly ConcurrentDictionary<string, Level> Known = new();

	internal static Level Register( string key, string mount, LevelReader level )
	{
		var lightmaps = level.ReadLightmaps();
		return Known[key] = lightmaps.Count > 0 ? new Level( mount, lightmaps ) : null;
	}

	/// <summary>The lightmaps a level was built with; null if it has none.</summary>
	internal static Level Of( string key ) => key is not null && Known.TryGetValue( key, out var level ) ? level : null;

	// frostbite_lightmap.hlsl's LightmapPlace.
	[StructLayout( LayoutKind.Sequential )]
	struct GpuPlace
	{
		public Vector2 Scale;
		public Vector2 Offset;
		public int Brightness, Shares, Direction, Sky;
	}

	GpuBuffer<GpuPlace> _places;
	// The shader knows them by their numbers alone, so they're held here.
	readonly List<Texture> _textures = new();

	protected override void OnStart()
	{
		Scene.RenderAttributes.Set( "FrostbiteRooms", Rooms > 0 ? 1f : 0f );
		if ( Key is null || !Known.TryGetValue( Key, out var level ) || level is not { Places.Count: > 0 } ) return;
		// A bake of the mount's own has all this light in it.
		if ( Components.Get<FrostbiteLightmap>() is { Baked: true } ) return;

		var maps = level.Lightmaps.Select( l => (Brightness: Load( level, l.Brightness ), Shares: Load( level, l.Shares ), Direction: Load( level, l.Direction ), Sky: Load( level, l.Sky )) ).ToList();
		if ( maps.Where( ( m, i ) => m.Brightness is null || m.Direction is null || m.Shares is null && level.Lightmaps[i].Shares is not null ).Any() )
		{
			Log.Warning( $"Frostbite: lightmaps of {Key} didn't load; its meshes keep the flat ambient light" );
			_textures.Clear();
			return;
		}

		_places = new GpuBuffer<GpuPlace>( level.Places.Count, GpuBuffer.UsageFlags.Structured, "frostbite lightmap places" );
		_places.SetData( level.Places.Select( p => new GpuPlace
		{
			Scale = p.Place.Scale,
			Offset = p.Place.Offset,
			Brightness = maps[p.Lightmap].Brightness.Index,
			Shares = maps[p.Lightmap].Shares?.Index ?? 0,
			Direction = maps[p.Lightmap].Direction.Index,
			Sky = maps[p.Lightmap].Sky?.Index ?? 0,
		} ).ToArray() );
		Scene.RenderAttributes.Set( "FrostbiteLightmapPlaces", _places );
		Scene.RenderAttributes.Set( "FrostbiteLightmapScale", Luminance );
		Scene.RenderAttributes.Set( "FrostbiteLightmapPlaceCount", level.Places.Count );
	}

	protected override void OnDestroy()
	{
		Scene?.RenderAttributes.Set( "FrostbiteRooms", 0f );
		Scene?.RenderAttributes.Set( "FrostbiteLightmapPlaceCount", 0 );
		_places?.Dispose();
		_places = null;
		_textures.Clear();
	}

	Texture Load( Level level, string name )
	{
		if ( name is null || Texture.Load( $"mount://{level.Mount}/{name}.vtex", false ) is not { IsValid: true, IsError: false } texture ) return null;
		_textures.Add( texture );
		return texture;
	}
}
