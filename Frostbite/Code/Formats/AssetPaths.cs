using System;
using System.Linq;

namespace Frostbite;

public static class AssetPaths
{
	public static string Expansion( string name, string[] prefixes )
	{
		if ( prefixes is null || prefixes.Length == 0 ) return "";
		int slash = name.IndexOf( '/' );
		if ( slash <= 0 ) return "";
		foreach ( var prefix in prefixes )
		{
			if ( slash > prefix.Length && name.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) && name[prefix.Length..slash].All( char.IsDigit ) )
				return name[..(slash + 1)];
		}
		return "";
	}

	public static string WithoutExpansion( string name, string[] prefixes ) => name[Expansion( name, prefixes ).Length..];
}
