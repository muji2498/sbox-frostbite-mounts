using System;
using System.Linq;
using Frostbite;
using Frostbite.Fb2017;

namespace FrostbiteMounts.Swbf2;

/// <summary>
/// A mounting implementation for STAR WARS Battlefront II.
/// </summary>
public sealed class Mount : FrostbiteGameMount
{
	public override string Ident => "swbf2";
	public override string Title => "STAR WARS Battlefront II";
	public override long AppId => 1237950;

	protected internal override FrostbiteFormats Formats => Fb2017Formats.Default;
	protected override string RequiredFile => "Data/layout.toc";
	protected override GameConventions Conventions => Swbf2Conventions.Value;

	protected override string RegisterGameContent( MountContext context )
	{
		RegisterDoorSounds( context );
		return $", {RegisterWeapons( context )} weapons, {RegisterLevels( context, displayGrades: true )} maps and {RegisterSpeech( context )} lines of speech";
	}

	// What levels' doors play as they open and close. They're named for doors (sw02_planets_..._sfx_automaticdoubledoor_small_01).
	void RegisterDoorSounds( MountContext context )
	{
		foreach ( var name in Database.Ebx.Keys.Where( k => k.Contains( "sound/", StringComparison.OrdinalIgnoreCase ) && k[(k.LastIndexOf( '/' ) + 1)..].Contains( "door", StringComparison.OrdinalIgnoreCase ) ) )
			foreach ( var on in new[] { "Open", "Close" } )
				context.Add( ResourceType.Sound, FrostbiteAmbienceLoader.EventPath( name, on ), new FrostbiteAmbienceLoader( name, true, loop: false, on: on ) );
	}

	// A map's planet and name from the menus' level information, in the game's own text (levels/mp/hoth_01/hoth_01 ->
	// Hoth: Outpost Delta); else from its folder (hoth_01 -> Hoth 01, sb_endor_01 -> Endor 01 (Space)).
	protected internal override string LevelTitle( string levelName )
	{
		var file = levelName[(levelName.LastIndexOf( '/' ) + 1)..];
		bool space = file.StartsWith( "sb_", StringComparison.OrdinalIgnoreCase );
		if ( LevelNames().TryGetValue( levelName, out var named ) ) return named;
		if ( space ) file = file[3..];
		var words = file.Split( '_', StringSplitOptions.RemoveEmptyEntries ).Select( w => char.ToUpperInvariant( w[0] ) + w[1..] );
		return string.Join( " ", words ) + (space ? " (Space)" : "");
	}

	Dictionary<string, string> _levelNames;

	// Level information assets sit in the menus' data, the base game's and each season's and mode's; the base game's
	// come first, and the first naming a level wins.
	Dictionary<string, string> LevelNames()
	{
		if ( _levelNames is not null || Database is not { } db ) return _levelNames ?? new();
		var names = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		var exactIds = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		if ( Text is { } text )
		{
			string Say( object value ) => Frostbite.Ebx.EbxObject.From( value )?["StringHash"] is int hash ? text[unchecked((uint)hash)] : null;
			foreach ( var name in db.Ebx.Keys.Where( n => n.Contains( "ui/data/gamemodes/levels/", StringComparison.OrdinalIgnoreCase ) ).OrderBy( n => n.Contains( '/' ) && !n.StartsWith( "ui/" ) ) )
			{
				try
				{
					if ( db.GetPartition( name )?.Root is not { Type: "LevelInformationAsset" } info || info.Get<string>( "LevelId" ) is not { Length: > 0 } id ) continue;
					var level = Say( info["LevelName"] );
					// A level that holds a capital ship's interior beside its ground map has a second information asset,
					// named for the ship (geonosis_02_dreadnought); the one named like the level names the map.
					bool exact = name[(name.LastIndexOf( '/' ) + 1)..].Equals( id[(id.LastIndexOf( '/' ) + 1)..], StringComparison.OrdinalIgnoreCase );
					if ( string.IsNullOrWhiteSpace( level ) || (names.ContainsKey( id ) && (!exact || exactIds.Contains( id ))) ) continue;
					if ( exact ) exactIds.Add( id );
					var planet = info["Planet"] is Frostbite.Ebx.EbxPointer { External: { } ext } && db.ResolveFileGuid( ext.FileGuid ) is { } p
						? Say( db.GetPartition( p )?.Root?["PlanetName"] ) : null;
					level = Frostbite.Localization.TitleCase( level );
					names[id] = string.IsNullOrWhiteSpace( planet ) || planet.Equals( level, StringComparison.OrdinalIgnoreCase ) ? level : $"{Frostbite.Localization.TitleCase( planet )}: {level}";
				}
				catch ( Exception e ) { Log.Warning( $"{name}: {e.Message}" ); }
			}
		}
		return _levelNames = names;
	}

	// Grenades, gadgets and sentries are skipped: they aren't guns you hold.
	int RegisterWeapons( MountContext context )
	{
		int count = 0;
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

		foreach ( var blueprint in Swbf2WeaponInfo.FindBlueprints( Database ) )
		{
			Swbf2WeaponInfo info;
			try { info = Swbf2WeaponInfo.Read( Database, blueprint ); }
			catch ( Exception e ) { Log.Trace( $"SWBF2: couldn't read weapon {blueprint}: {e.Message}" ); continue; }

			if ( info is null || !IsHandheldGun( info ) || !seen.Add( info.Id ) ) continue;

			var pickup = new WeaponPrefab( info, WeaponPrefab.Kind.Pickup );
			pickup.Tags.Add( "weapon" );
			context.Add( ResourceType.PrefabFile, WeaponPrefab.PickupPath( info ), pickup );
			context.Add( ResourceType.PrefabFile, WeaponPrefab.WorldModelPath( info ), new WeaponPrefab( info, WeaponPrefab.Kind.WorldModel ) );
			context.Add( ResourceType.PrefabFile, WeaponPrefab.ViewModelPath( info ), new WeaponPrefab( info, WeaponPrefab.Kind.ViewModel ) );
			if ( info.Mesh1p is not null && info.AntWeapon != Guid.Empty ) context.Add( ResourceType.Model, ViewModelLoader.ModelName( info ), new ViewModelLoader( info ) );
			foreach ( var key in WeaponAudio.Keys )
				context.Add( ResourceType.Sound, WeaponAudio.SoundPath( info, key ), new WeaponSoundLoader( info, key ) );
			count++;
		}

		return count;
	}

	// The first person rig holds on to this database and its animation banks.
	protected override void ReleaseGameContent()
	{
		FirstPersonRig.Release();
		WeaponAudio.Release();
	}

	static bool IsHandheldGun( Swbf2WeaponInfo w )
	{
		var mesh = w.Mesh3p;
		if ( mesh.Contains( "nomesh" ) || mesh.Contains( "invisible" ) ) return false;
		foreach ( var word in new[] { "grenade", "gadget", "sentry", "concussion", "impact_mesh", "shocktrap", "deathray" } )
			if ( w.Id.Contains( word ) || mesh.Contains( word ) ) return false;
		return true;
	}
}
