using System;
using System.Collections.Concurrent;
using Frostbite.Levels;

namespace FrostbiteMounts;

/// <summary>
/// A level's sky as a material.
/// </summary>
sealed class FrostbiteSkyLoader( string levelName ) : ResourceLoader<FrostbiteGameMount>
{
	public static string NameOf( string levelName ) => levelName + "_sky";

	// Each level's environment as its scene read it, to save reading the level twice.
	internal static readonly ConcurrentDictionary<(string Mount, string Level), LevelEnvironment> Known = new();

	const string Shader = "shaders/frostbite/frostbite_sky.shader";

	protected override object Load()
	{
		var db = Host.Database;
		if ( db is null ) return null;

		try
		{
			if ( !Known.TryGetValue( (Host.Ident, levelName), out var environment ) )
				Known[(Host.Ident, levelName)] = environment = LevelReader.Read( db, levelName ).Environment;
			return Build( Host, environment, Path );
		}
		catch ( Exception e )
		{
			Log.Warning( $"{Host.Title} {levelName}: sky failed: {e.Message}" );
			return null;
		}
	}

	internal static Material Build( FrostbiteGameMount host, LevelEnvironment environment, string name )
	{
		if ( environment?.PanoramicTexture is not { } texture || host.LoadTexture( texture ) is not { } panorama ) return null;

		var material = FrostbiteMaterials.New( name, Shader );
		material.Set( "g_tPanorama", panorama );
		var uv = environment.PanoramicUV;
		material.Set( "g_vPanoramicUV", new Vector4( uv.x, uv.y, uv.z, uv.w ) );
		material.Set( "g_flPanoramicRotation", environment.PanoramicRotation );
		material.Set( "g_flPanoramicTile", environment.PanoramicTile );
		material.Set( "g_flBrightness", environment.SkyBrightness );

		// SunSize is the disc's angular radius, SunDiscColor its brightness.
		var toSun = FrostbiteLevelLoader.ToSun( environment );
		material.Set( "g_vSunDirection", new Vector4( toSun.x, toSun.y, toSun.z, environment.SunSize ) );
		var sunColor = environment.SunDiscColor;
		material.Set( "g_vSunColor", new Vector4( sunColor.x, sunColor.y, sunColor.z, 0 ) );

		var alpha = environment.PanoramicAlphaTexture is { } alphaName ? host.LoadTexture( alphaName ) : null;
		var gradient = environment.SkyGradientTexture is { } gradientName ? host.LoadTexture( gradientName ) : null;
		bool layered = alpha is not null && gradient is not null;
		material.Set( "g_flLayered", layered ? 1f : 0f );
		if ( layered ) material.Set( "g_tPanoramaAlpha", alpha );
		// A panorama that goes on below the horizon.
		bool below = gradient is not null && uv.z < 0;
		material.Set( "g_flGradientBelow", below ? 1f : 0f );
		if ( layered || below )
		{
			material.Set( "g_tGradient", gradient );
			// The gradient's middle column faces the sun.
			material.Set( "g_flSunBearing", MathF.Atan2( toSun.y, toSun.x ) );
		}
		return material;
	}
}
