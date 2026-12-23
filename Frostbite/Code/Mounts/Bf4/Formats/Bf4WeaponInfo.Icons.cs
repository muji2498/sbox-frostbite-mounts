using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;

namespace FrostbiteMounts.Bf4;

public sealed partial class Bf4WeaponInfo
{
	// Nothing in the client links a weapon to its line art, so it's found by name.
	static string FindIcon( AssetDatabase db, string id )
	{
		var icons = LineArt.GetValue( db, ListLineArt );
		if ( IconAliases.TryGetValue( id, out var alias ) ) id = alias;
		id = Letters( id );

		string best = null;
		int bestScore = 0, bestGap = int.MaxValue;
		foreach ( var (stem, name) in icons )
		{
			var letters = Letters( stem );
			int score = letters == id ? 3
				: letters.Length >= 3 && (letters.StartsWith( id ) || id.StartsWith( letters )) ? 2
				: stem.Split( '_', '-' ).Any( w => w.Length >= 3 && id.StartsWith( Letters( w ) ) ) ? 1 : 0;
			int gap = Math.Abs( letters.Length - id.Length );
			if ( score > bestScore || score == bestScore && score > 0 && (gap < bestGap || gap == bestGap && string.CompareOrdinal( name, best ) < 0) )
				(best, bestScore, bestGap) = (name, score, gap);
		}
		return best;
	}

	static readonly Dictionary<string, string> IconAliases = new( StringComparer.OrdinalIgnoreCase )
	{
		["acr"] = "acwr", ["at4"] = "m136", ["nlaw"] = "mbt_law", ["serbushorty"] = "shorty12g",
	};

	static readonly System.Runtime.CompilerServices.ConditionalWeakTable<AssetDatabase, List<(string Stem, string Name)>> LineArt = new();

	static List<(string Stem, string Name)> ListLineArt( AssetDatabase db )
	{
		const string suffix = "_lineart";
		var list = new List<(string, string)>();
		foreach ( var name in db.Res.Keys )
		{
			if ( !SplitExpansion( name ).Path.StartsWith( "ui/art/persistence/", StringComparison.OrdinalIgnoreCase ) || !name.EndsWith( suffix, StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( !name.Contains( "/weapons/lineart/", StringComparison.OrdinalIgnoreCase ) && !name.Contains( "/kititem/lineart/", StringComparison.OrdinalIgnoreCase ) ) continue;
			var file = name[(name.LastIndexOf( '/' ) + 1)..^suffix.Length].ToLowerInvariant();
			if ( !file.StartsWith( '_' ) ) list.Add( (file, name) );
		}
		return list;
	}

	static string Letters( string s ) => new( s.ToLowerInvariant().Where( char.IsLetterOrDigit ).ToArray() );
}
