using System.Collections.Generic;
using System.Linq;
using Sandbox.UI;

namespace FrostbiteMounts;

/// <summary>
/// A menu a map adds to the game's menu bar while it's loaded, for the host and admins to change it with.
/// </summary>
public abstract class FrostbiteMapMenu : Component
{
	protected abstract string Title { get; }

	/// <summary>Fills the empty menu for the maps as they are, each time it's opened.</summary>
	protected abstract void Fill( Menu menu );

	protected static bool CanUse => !Networking.IsActive || FrostbiteLogic.Allowed( Connection.Local );

	TimeSince _looked = 1;

	protected override void OnUpdate()
	{
		// The bar comes and goes with the context menu, so it's looked for now and then.
		if ( _looked < 0.5f ) return;
		_looked = 0;
		foreach ( var bar in Bars() )
			if ( !bar.Menus.Any( m => m.Text == Title ) ) bar.AddMenu( Create() );
	}

	IEnumerable<MenuBar> Bars() =>
		Scene.GetAllComponents<PanelComponent>().Select( p => p.Panel ).Where( p => p is not null )
			.SelectMany( p => p.Descendants ).Where( p => p.HasClass( "settings-bar" ) )
			.SelectMany( p => p.Children.OfType<MenuBar>() ).ToList();

	Menu Create()
	{
		var menu = new Menu( Title, null );
		Refill( menu );
		menu.AboutToShow += _ => Refill( menu );
		return menu;
	}

	void Refill( Menu menu )
	{
		menu.Clear();
		Fill( menu );
	}

	protected static void AddNote( Menu menu, string text ) => menu.AddOption( text, null, null ).Enabled = false;

	// The menu jumps its highlight to the next option starting with a letter typed while it's open; the zero-width space stops that.
	protected static string NoJump( string text ) => "\u200B" + text;

	protected static void Gate( Menu option, bool canUse )
	{
		option.Enabled = canUse;
		if ( !canUse ) option.Tooltip = "Host and admins only";
	}
}
