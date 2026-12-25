using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox.UI;

namespace FrostbiteMounts;

/// <summary>
/// A Time of Day menu that reloads the map's scene for another of its times of day, with that time's sky, lighting and ambience.
/// </summary>
public sealed class FrostbiteTimeMenu : FrostbiteMapMenu
{
	protected override string Title => "Time of Day";

	[Property] public string Mount { get; set; }
	[Property] public string Level { get; set; }
	[Property] public string Mode { get; set; }
	[Property] public List<string> Times { get; set; } = new();
	[Property] public string Current { get; set; }

	protected override void Fill( Menu menu )
	{
		var levels = Scene.GetAllComponents<FrostbiteTimeMenu>().Where( l => l.Times.Count > 1 ).ToList();
		if ( levels.Count == 0 )
		{
			AddNote( menu, "No time of day options on this map" );
			return;
		}

		bool canUse = CanUse;
		foreach ( var level in levels )
		{
			var (mount, name, mode) = (level.Mount, level.Level, level.Mode);
			var target = levels.Count == 1 ? menu : menu.AddMenu( NoJump( name[(name.LastIndexOf( '/' ) + 1)..] ), "map" );
			foreach ( var time in level.Times )
			{
				bool current = string.Equals( time, level.Current, StringComparison.OrdinalIgnoreCase );
				var icon = time.Equals( "Night", StringComparison.OrdinalIgnoreCase ) ? "dark_mode" : "light_mode";
				var option = target.AddOption( NoJump( time ), current ? "radio_button_checked" : icon, () => RequestTime( mount, name, mode, time ) );
				Gate( option, canUse && !current );
				if ( current ) option.Tooltip = "Active";
			}
		}
	}

	[Rpc.Host]
	static void RequestTime( string mount, string level, string mode, string time )
	{
		if ( FrostbiteLogic.Allowed( Rpc.Caller ) ) Load( mount, level, mode, time );
	}

	static void Load( string mount, string level, string mode, string time )
	{
		var path = FrostbiteLevelLoader.ScenePath( mount, level, mode, time );
		var menu = Game.ActiveScene?.GetAllComponents<FrostbiteTimeMenu>().FirstOrDefault( m => m.Mount == mount && m.Level == level );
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
