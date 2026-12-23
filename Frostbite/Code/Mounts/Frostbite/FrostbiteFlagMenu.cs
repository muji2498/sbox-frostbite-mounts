using System.Collections.Generic;
using System.Linq;
using Sandbox.UI;

namespace FrostbiteMounts;

/// <summary>
/// A Flags menu that hands the map's capture points to a team.
/// </summary>
public sealed class FrostbiteFlagMenu : FrostbiteMapMenu
{
	protected override string Title => "Flags";

	protected override void Fill( Menu menu )
	{
		var points = Scene.GetAllComponents<FrostbiteCapturePoint>().OrderBy( p => p.Key ).ThenBy( p => p.Label ).ToList();
		if ( points.Count == 0 )
		{
			AddNote( menu, "No flags on this map" );
			return;
		}

		bool canUse = CanUse;
		foreach ( var point in points )
		{
			var key = point.Key;
			int index = point.Index;
			var state = point.Owner != 0 ? point.TeamName( point.Owner ) : point.Raiser != 0 ? $"{point.TeamName( point.Raiser )} taking it" : "Neutral";
			var sub = menu.AddMenu( NoJump( $"{point.Label}: {state}" ), "flag" );
			foreach ( int team in new[] { 1, 2, 0 } )
				Gate( sub.AddOption( NoJump( point.TeamName( team ) ), team == 0 ? "outlined_flag" : "flag", () => FrostbiteCapturePoint.RequestOwner( key, index, team ) ), canUse );
		}
		menu.AddSeparator();
		foreach ( var key in points.Select( p => p.Key ).Distinct() )
			Gate( menu.AddOption( NoJump( "Reset" ), "restart_alt", () => FrostbiteCapturePoint.RequestReset( key ) ), canUse );
	}
}
