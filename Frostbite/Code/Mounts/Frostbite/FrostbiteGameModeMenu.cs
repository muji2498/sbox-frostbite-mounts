using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox.UI;

namespace FrostbiteMounts;

/// <summary>
/// A Game Mode menu that loads the map's scene for another of its game modes, with that mode's sub worlds, layers and flags.
/// </summary>
public sealed class FrostbiteGameModeMenu : FrostbiteMapMenu
{
	protected override string Title => "Game Mode";

	[Property] public string Mount { get; set; }
	[Property] public string Level { get; set; }
	[Property] public List<string> Modes { get; set; } = new();
	[Property] public string Current { get; set; }

	protected override void Fill( Menu menu )
	{
		var levels = Scene.GetAllComponents<FrostbiteGameModeMenu>().Where( l => l.Modes.Count > 0 ).ToList();
		if ( levels.Count == 0 )
		{
			AddNote( menu, "No game modes on this map" );
			return;
		}

		bool canUse = CanUse;
		foreach ( var level in levels )
		{
			var (mount, name) = (level.Mount, level.Level);
			// One map: its modes right in the menu; more: a submenu each.
			var target = levels.Count == 1 ? menu : menu.AddMenu( NoJump( name[(name.LastIndexOf( '/' ) + 1)..] ), "map" );
			foreach ( var mode in level.Modes )
			{
				bool current = string.Equals( mode, level.Current, StringComparison.OrdinalIgnoreCase );
				var option = target.AddOption( NoJump( mode ), current ? "radio_button_checked" : "radio_button_unchecked", () => RequestMode( mount, name, mode ) );
				Gate( option, canUse && !current );
				if ( current ) option.Tooltip = "Playing now";
			}
		}
	}

	[Rpc.Host]
	static void RequestMode( string mount, string level, string mode )
	{
		if ( FrostbiteLogic.Allowed( Rpc.Caller ) ) Load( mount, level, mode );
	}

	// The mode's scene replaces the map: in the MapInstance that loaded it where one did (as the map the game launched
	// on too, which such an instance tries first), else as the active scene.
	static void Load( string mount, string level, string mode )
	{
		var path = FrostbiteLevelLoader.ScenePath( mount, level, mode );
		var menu = Game.ActiveScene?.GetAllComponents<FrostbiteGameModeMenu>().FirstOrDefault( m => m.Mount == mount && m.Level == level );
		if ( menu?.Components.GetInAncestorsOrSelf<MapInstance>( true ) is { } map )
		{
			LaunchArguments.Map = path;
			map.MapName = path;
			map.Enabled = false;
			map.Enabled = true;
			return;
		}
		Game.ChangeScene( path );
	}
}
