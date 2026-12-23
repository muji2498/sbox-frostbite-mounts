using System;

namespace Frostbite.Video;

/// <summary>
/// What a surface's shader names the picture of its level's movie by, as it names its textures: brightness and how far
/// the colour is to red and to blue, each a texture of one channel.
/// </summary>
public static class MoviePlanes
{
	public const string Brightness = "movie/y", Red = "movie/cr", Blue = "movie/cb";

	public static readonly string[] All = { Brightness, Red, Blue };

	public static bool Has( string texture ) => Array.IndexOf( All, texture ) >= 0;
}
