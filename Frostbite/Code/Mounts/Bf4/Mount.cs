using System;
using System.Linq;
using Frostbite;
using Frostbite.Fb2013;
using Frostbite.Levels;

namespace FrostbiteMounts.Bf4;

/// <summary>
/// A mounting implementation for Battlefield 4.
/// </summary>
public sealed class Mount : FrostbiteGameMount
{
	public override string Ident => "bf4";
	public override string Title => "Battlefield 4";
	public override long AppId => 1238860;

	protected internal override FrostbiteFormats Formats => Fb2013Formats.Default;
	protected override string RequiredFile => "Data/cas.cat";

	protected override GameConventions Conventions => Bf4Conventions.Value;

	// The HUD's minimap, as Battlefield 4's HUD screen lays it out, turning beneath the player's icon with the compass round its edge.
	protected internal override bool ConfigureLevelHud( FrostbiteHud hud )
	{
		if ( Database is not { } db ) return false;
		hud.Widget = "ui/cppscreens/hudscreenroot";
		if ( db.GetPartition( "ui/cppscreens/hudscreen" )?.Root is { } screen )
		{
			hud.DesignHeight = screen.Get( "ScreenLayoutHeight", 720f );
			hud.FieldOfView = screen.Get( "FieldOfView", 0f );
		}
		hud.Show = new() { "MinimapWidget" };
		// Game mode scores, squads, the commander and the other views of the map need a game mode or a vehicle.
		hud.Hidden = new() { "GameModeInfo", "Squadlist", "CommanderPresence", "AirRadar", "StandardVisualSP", "OrdersWidget", "ViewSizeDescription", "ViewSizeDescBox", "playerFrustum" };
		hud.Minimap = "Minimap";
		var visual = db.GetPartition( "ui/elements/widgets/minimapvisualwidget" )?.Root?.GetObject( "Object" );
		if ( visual?["NativeViewWidth"] is IConvertible width )
			hud.MinimapViewWidth = Convert.ToSingle( width ) * FrostbiteModelLoader.Scale;
		hud.MinimapIcons = "ui/assets/iconsingame";
		hud.MinimapIconSheet = "mc_iconsIngameBig";
		hud.MinimapPlayerIcon = "LocalPlayer";
		hud.MinimapCompass = new() { "N", "E", "S", "W" };
		hud.MinimapCompassFont = "$MENU_bold";
		hud.MinimapCompassSize = 14;
		hud.MinimapCompassColor = new Color( 0.95f, 0.95f, 0.95f, 0.8f );
		if ( visual is not null ) ConfigureMinimapMarkers( hud, visual );
		return true;
	}

	// The map's tint, the combat area (stripes outside it, a line along its edge) and the capture points' areas, as the
	// minimap widget gives them. The flags are the icon sheet's, coloured as the icons are.
	static void ConfigureMinimapMarkers( FrostbiteHud hud, Frostbite.Ebx.EbxObject visual )
	{
		Color? ColorOf( string field ) => visual.GetObject( field ) is { } c && c.GetObject( "Rgb" ) is { } rgb
			? new Color( rgb.Get( "x", 1f ), rgb.Get( "y", 1f ), rgb.Get( "z", 1f ), c.Get( "Alpha", 1f ) ) : null;

		if ( ColorOf( "MinimapColor" ) is { } tint ) hud.MinimapTint = tint;
		if ( !visual.Get( "RenderCombatArea", true ) ) hud.MinimapAreas = new();
		if ( ColorOf( "AreaColor" ) is { } area ) hud.MinimapOutsideColor = area;
		if ( ColorOf( "SecondaryColor" ) is { } between ) hud.MinimapOutsideStripeColor = between;
		if ( ColorOf( "LineColor" ) is { } line ) hud.MinimapEdgeColor = line;
		hud.MinimapEdgeWidth = visual.Get( "LineWidth", 2f );
		hud.MinimapOutsidePattern = visual.Get( "PatternWidth", 14f );
		hud.MinimapOutsideSoftness = visual.Get( "PatternSoftness", 1f );

		hud.MinimapFlagIcons = new() { "NeutralFlag", "FriendlyFlag", "EnemyFlag" };
		hud.MinimapFlagSize = 26;
		hud.MinimapFlagFont = "$MENU_bold";
		hud.MinimapFlagLetterSize = 11;
		hud.MinimapTeamColors = new() { new Color( 0.41f, 0.73f, 0.93f ), new Color( 0, 0.59f, 0.96f ), new Color( 0.96f, 0.34f, 0.02f ) };
		if ( visual.Get( "UseCapturePointAreaNeutralColor", false ) && ColorOf( "CapturePointAreaNeutralColor" ) is { } neutral ) hud.MinimapTeamColors[0] = neutral;
		hud.MinimapCaptureAreaAlpha = visual.Get( "RenderCapturePointArea", true ) ? visual.Get( "CapturePointAreaAlpha", 0f ) : 0;
		hud.MinimapCaptureBlinkRate = visual.Get( "CapturePointBlinkRate", 0f );
	}

	// Capture points draw their own flags, and the rest (the commander's assets, an objective's use prompts) aren't drawn.
	protected internal override (string[] Icons, int Team)? MapMarkerIcons( Frostbite.Levels.LevelMapMarker marker )
	{
		string[] target = { "ObjectiveGeneral", "ObjectiveDefender", "ObjectiveAttack" };
		var prefab = marker.Prefab?[(marker.Prefab.LastIndexOf( '/' ) + 1)..].ToLowerInvariant() ?? "";
		return prefab switch
		{
			// Rush's M-COMs, which team 2 defends: the marker itself names no team.
			"rush_base_objective" => (target, 2),
			"titan_crate_objective" => (target, marker.Team),
			"msat_obl" when marker.Label is not null => (target, marker.Team),
			"obliterationobject" or "eliminationbomb" => (new[] { "ObjectiveNeutralItem" }, 0),
			_ when prefab.StartsWith( "ctf_flag_" ) => (new[] { "NeutralFlag", "FriendlyFlag", "EnemyFlag" }, marker.Team),
			_ => null,
		};
	}

	protected internal override IEnumerable<string> LevelThumbnails( string levelName, LevelDescription description )
	{
		var file = levelName[(levelName.LastIndexOf( '/' ) + 1)..].ToLowerInvariant();
		var folder = levelName[..levelName.LastIndexOf( '/' )].ToLowerInvariant();
		yield return $"{folder}/ui/{file}_loading01";
		if ( Database is { } db )
			foreach ( var k in db.Res.Keys
				.Where( k => k.StartsWith( $"{folder}/ui/", StringComparison.OrdinalIgnoreCase ) && k.Contains( "loading", StringComparison.OrdinalIgnoreCase ) )
				.OrderBy( k => k.EndsWith( "1" ) ? 0 : 1 ).ThenBy( k => k, StringComparer.OrdinalIgnoreCase ) )
				yield return k;
		if ( file.StartsWith( "mp_" ) )
		{
			yield return $"ui/art/menu/levelthumbs/mp_thumbnail_generaluse_{file[3..]}";
			yield return $"ui/art/menu/levelthumbs/mp_thumbnail_serverbrowser_{file[3..]}";
		}
		if ( description is { SortIndex: >= 0 } && file.StartsWith( "sp_" ) )
			yield return $"ui/art/menu/sp/sp_campaignscreenshot_level-{description.SortIndex + 1:00}";
		if ( levelName.IndexOf( '/' ) is > 0 and var slash && EventThumbnails.TryGetValue( levelName[..slash], out var eventThumbnail ) )
			yield return eventThumbnail;
	}

	// Expansions whose levels have no thumbnail of their own show their event's.
	static readonly Dictionary<string, string> EventThumbnails = new( StringComparer.OrdinalIgnoreCase )
	{
		["xp5"] = "ui/art/menu/levelthumbs/quickmatch_thumbnail_nightoperations",
		["xp6"] = "ui/art/menu/levelthumbs/quickmatch_thumbnail_cmp",
	};

	protected override string RegisterGameContent( MountContext context )
	{
		var watch = System.Diagnostics.Stopwatch.StartNew();
		string Timed( int count, string what ) { var line = $"{count} {what} ({watch.ElapsedMilliseconds} ms)"; watch.Restart(); return line; }
		var weapons = Timed( RegisterWeapons( context ), "weapons" );
		var soldiers = Timed( RegisterSoldiers( context ), "soldiers" );
		var levels = Timed( RegisterLevels( context ), "maps" );
		var ambience = Timed( RegisterAmbience( context ), "ambient sounds" );
		var speech = Timed( RegisterSpeech( context ), "lines of speech" );
		return $", {weapons}, {soldiers}, {levels}, {ambience} and {speech}";
	}

	// Each army's kits as NPCs, their meshes rigged for the citizen that animates them.
	int RegisterSoldiers( MountContext context )
	{
		int count = 0;
		var rigged = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var kit in SoldierPrefab.Kits( Database ) )
		{
			foreach ( var mesh in kit.Meshes.Where( rigged.Add ) )
				context.Add( ResourceType.Model, CitizenRig.PathOf( mesh )[..^".vmdl".Length], CitizenRig.Loader( mesh ) );

			var prefab = new SoldierPrefab( kit );
			prefab.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, kit.Path, prefab );
			count++;
		}
		return count;
	}

	int RegisterAmbience( MountContext context )
	{
		int count = 0;
		foreach ( var name in Database.Ebx.Keys.Where( IsAmbience ) )
		{
			context.Add( ResourceType.Sound, FrostbiteAmbienceLoader.PathOf( name, false ), new FrostbiteAmbienceLoader( name, false ) );
			context.Add( ResourceType.Sound, FrostbiteAmbienceLoader.PathOf( name, true ), new FrostbiteAmbienceLoader( name, true ) );
			// A level's logic can play any of its sounds once.
			context.Add( ResourceType.Sound, FrostbiteAmbienceLoader.OncePath( name ), new FrostbiteAmbienceLoader( name, true, loop: false ) );
			count++;
		}
		foreach ( var name in Database.Ebx.Keys.Where( IsGameplaySound ) )
		{
			if ( IsAmbience( name ) ) continue;
			context.Add( ResourceType.Sound, FrostbiteAmbienceLoader.PathOf( name, true ), new FrostbiteAmbienceLoader( name, true ) );
			context.Add( ResourceType.Sound, FrostbiteAmbienceLoader.OncePath( name ), new FrostbiteAmbienceLoader( name, true, loop: false ) );
		}
		foreach ( var name in Database.Ebx.Keys.Where( IsOneShot ) )
			if ( !IsAmbience( name ) && !IsGameplaySound( name ) )
				context.Add( ResourceType.Sound, FrostbiteAmbienceLoader.OncePath( name ), new FrostbiteAmbienceLoader( name, true, loop: false ) );
		// Sounds stored with props, which only their type tells apart.
		foreach ( var name in Database.FindByRootType( "objects/", "SoundPatchConfigurationAsset" ) )
			if ( !IsAmbience( name ) && !IsGameplaySound( name ) && !IsOneShot( name ) )
				context.Add( ResourceType.Sound, FrostbiteAmbienceLoader.OncePath( name ), new FrostbiteAmbienceLoader( name, true, loop: false ) );
		return count;
	}

	// BF4's sound tree: level ambiences and the props' sounds, explosions and vehicles, and one-shots a level's logic plays.
	static bool IsGameplaySound( string ebxName ) =>
		ebxName.StartsWith( "sound/explosions/", StringComparison.OrdinalIgnoreCase ) || ebxName.StartsWith( "sound/vehicles/", StringComparison.OrdinalIgnoreCase )
		|| (ebxName.StartsWith( "sound/levels/", StringComparison.OrdinalIgnoreCase ) && ebxName.Contains( "/sfx/", StringComparison.OrdinalIgnoreCase ));

	static bool IsOneShot( string ebxName ) =>
		System.Text.RegularExpressions.Regex.IsMatch( ebxName, @"(^|/)sound/(destruction|gamesounds|ui|bullet_craft)/", System.Text.RegularExpressions.RegexOptions.IgnoreCase )
		&& !ebxName.EndsWith( "_wave", StringComparison.OrdinalIgnoreCase ) && !ebxName.EndsWith( "_wav", StringComparison.OrdinalIgnoreCase );

	static bool IsAmbience( string ebxName ) =>
		(ebxName.Contains( "sound/level", StringComparison.OrdinalIgnoreCase ) || ebxName.Contains( "sound/objects/", StringComparison.OrdinalIgnoreCase ))
		&& !ebxName.EndsWith( "_wave", StringComparison.OrdinalIgnoreCase ) && !ebxName.EndsWith( "_wav", StringComparison.OrdinalIgnoreCase );

	// The first person rig and the guns' decoded sounds hold on to this database.
	protected override void ReleaseGameContent()
	{
		FirstPersonRig.Release();
		WeaponAudio.Release();
	}

	// Soldier guns and launchers as Sandbox weapons; other gadgets are skipped.
	int RegisterWeapons( MountContext context )
	{
		int count = 0;
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

		foreach ( var blueprint in Bf4WeaponInfo.FindBlueprints( Database ) )
		{
			Bf4WeaponInfo info;
			try { info = Bf4WeaponInfo.Read( Database, blueprint ); }
			catch ( Exception e ) { Log.Trace( $"BF4: couldn't read weapon {blueprint}: {e.Message}" ); continue; }

			if ( info is null || !seen.Add( info.Id ) ) continue;

			var pickup = new WeaponPrefab( info, WeaponPrefab.Kind.Pickup );
			pickup.Tags.Add( "weapon" );
			context.Add( ResourceType.PrefabFile, WeaponPrefab.PickupPath( info ), pickup );
			context.Add( ResourceType.PrefabFile, WeaponPrefab.WorldModelPath( info ), new WeaponPrefab( info, WeaponPrefab.Kind.WorldModel ) );
			context.Add( ResourceType.PrefabFile, WeaponPrefab.ViewModelPath( info ), new WeaponPrefab( info, WeaponPrefab.Kind.ViewModel ) );
			context.Add( ResourceType.Model, GunModelLoader.ModelName( info ), new GunModelLoader( info ) );
			if ( info.Mesh1p is not null ) context.Add( ResourceType.Model, ViewModelLoader.ModelName( info ), new ViewModelLoader( info ) );
			if ( info.FireSound is not null )
				foreach ( var key in WeaponAudio.Keys )
					context.Add( ResourceType.Sound, WeaponAudio.SoundPath( info, key ), new WeaponSoundLoader( info, key ) );
			count++;
		}

		return count;
	}
}
