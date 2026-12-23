using System.Collections.Generic;
using System.Linq;
using Sandbox.UI;

namespace FrostbiteMounts;

/// <summary>
/// The stages the map's game mode goes through, and which one it's at. A Stage menu moves it on; the minimap shows the
/// stage's combat area and markers.
/// </summary>
public sealed class FrostbiteStageMenu : FrostbiteMapMenu
{
	protected override string Title => "Stage";

	/// <summary>The level this is for, as its logic names it.</summary>
	[Property] public string Key { get; set; }
	[Property] public int Stages { get; set; }

	/// <summary>The stage the match is at, from 0; -1 shows them all.</summary>
	[Property] public int Current { get; set; }

	protected override void Fill( Menu menu )
	{
		var levels = Scene.GetAllComponents<FrostbiteStageMenu>().Where( l => l.Stages > 0 ).OrderBy( l => l.Key ).ToList();
		if ( levels.Count == 0 )
		{
			AddNote( menu, "No stages in this game mode" );
			return;
		}

		bool canUse = CanUse;
		foreach ( var level in levels )
		{
			if ( level != levels[0] ) menu.AddSeparator();
			var key = level.Key;
			for ( int i = 0; i <= level.Stages; i++ )
			{
				int stage = i < level.Stages ? i : -1;
				var option = menu.AddOption( NoJump( stage < 0 ? "All" : $"Stage {stage + 1}" ), stage == level.Current ? "radio_button_checked" : "radio_button_unchecked", () => RequestStage( key, stage ) );
				Gate( option, canUse );
			}
		}
	}

	[Rpc.Host]
	static void RequestStage( string key, int stage )
	{
		if ( FrostbiteLogic.Allowed( Rpc.Caller ) ) SetStage( key, stage );
	}

	/// <summary>Moves a level to a stage for everyone; on the host only. A game mode can call it as its match goes on.</summary>
	public static void SetStage( string key, int stage )
	{
		if ( Networking.IsActive && !Networking.IsHost ) return;
		if ( Find( key ) is { } level && stage >= -1 && stage < level.Stages ) Broadcast( key, stage );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Broadcast( string key, int stage )
	{
		if ( Find( key ) is { } level ) level.Current = stage;
	}

	static FrostbiteStageMenu Find( string key ) => Game.ActiveScene?.GetAllComponents<FrostbiteStageMenu>().FirstOrDefault( l => l.Key == key );
}
