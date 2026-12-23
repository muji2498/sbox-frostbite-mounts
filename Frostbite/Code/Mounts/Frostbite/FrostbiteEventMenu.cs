using System.Collections.Generic;
using System.Linq;
using Sandbox.UI;

namespace FrostbiteMounts;

/// <summary>
/// A menu that sets off the map's events.
/// </summary>
public sealed class FrostbiteEventMenu : FrostbiteMapMenu
{
	/// <summary>What the game calls them, the menu's title.</summary>
	[Property] public string EventsTitle { get; set; } = "Level Events";

	protected override string Title => EventsTitle;

	protected override void Fill( Menu menu )
	{
		var levels = Scene.GetAllComponents<FrostbiteLogic>().Where( l => l.Events.Count > 0 ).ToList();
		if ( levels.Count == 0 )
		{
			AddNote( menu, "Nothing to set off on this map" );
			return;
		}

		bool canUse = CanUse;
		foreach ( var level in levels )
		{
			var key = level.Key;
			// One map: its events right in the menu; more: a submenu each.
			var target = levels.Count == 1 ? menu : menu.AddMenu( NoJump( key[(key.IndexOf( ':' ) + 1)..] ), "map" );
			foreach ( var ev in level.Events )
			{
				int timeline = ev.Timeline;
				if ( ev.Weather )
				{
					var state = level.IsPlaying( timeline ) ? " (coming in)" : "";
					Gate( target.AddOption( NoJump( $"Weather: {ev.Name}{state}" ), "thunderstorm", () => FrostbiteLogic.RequestWeather( key, timeline, false ) ), canUse );
					Gate( target.AddOption( NoJump( $"Weather: {ev.Name} now" ), "bolt", () => FrostbiteLogic.RequestWeather( key, timeline, true ) ), canUse );
					continue;
				}
				var detail = level.IsPlaying( timeline ) ? "playing" : ev.Breakables.Count > 0 ? $"breaks {ev.Breakables.Count}" : $"{ev.Meshes} meshes";
				Gate( target.AddOption( NoJump( $"{ev.Name} ({detail})" ), "bolt", () => FrostbiteLogic.RequestTrigger( key, timeline ) ), canUse );
			}
			target.AddSeparator();
			Gate( target.AddOption( NoJump( "Reset" ), "restart_alt", () => FrostbiteLogic.RequestReset( key ) ), canUse );
		}
	}
}
