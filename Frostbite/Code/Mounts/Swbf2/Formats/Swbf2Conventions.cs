using Frostbite;

namespace FrostbiteMounts.Swbf2;

/// <summary>
/// What STAR WARS Battlefront II follows that its files don't state.
/// </summary>
static class Swbf2Conventions
{
	// Built per mount: hot reload keeps static fields, so a stored instance would keep an older build's values.
	public static GameConventions Value => new()
	{
		TextDatabase = "localization/wslocalization_english",
		ExpansionPrefixes = new[] { "s" },
		// The menus, the campaign's root and the tutorial.
		SkippedLevelWords = new[] { "frontend", "rootlevel", "initialexperience" },
		WeaponRoots = new[] { "gameplay/equipment/" },
		SoundRoots = new[] { "sound/", "s", "a3/", "addons/" },
		AudioSystem = "sound/system/audiosystem",
		// The heroes' grunts and the emotes are kept with the characters.
		SpeechFolders = new[] { "sound/vo/", "sound/sp/vo/", "sound/characters/shared/heroefforts/", "sound/characters/shared/emotes/" },

		// Its shared rigs (a humanoid's, say) aren't named as skeletons: their folder finds them.
		SkeletonRoots = new[] { "characters/rigs/" },
		PreferredSkeletonPaths = new[] { "rigs/humanoids/" },
		AvoidedSkeletonWords = new[] { "_1p" },

		// Levels: layers whose objects the level lists, each mode's sub worlds loaded by the mode, spawns placed by entity.
		LevelLayers = true,
		GameModeSubWorlds = true,
		SpawnEntityTypes = new[] { "AlternateSpawnEntityData" },
		// The menu room each level keeps far off the map.
		SkippedSubWorldEndings = new[] { "/lobby" },
		// Day light before the rest, night last.
		WeatherSubWorldWords = new[] { "sunny", "cloudy", "overcast", "day", "foggy", "misty", "dusk", "sunset", "night" },
		// Interiors' environments are switched by volumes, and on some levels the outdoors' is too.
		SwitchedEnvironmentsStartAlone = true,
		// The full ground battle with AI, else Galactic Assault, Blast, or Starfighter Assault in space.
		PreferredGameModes = new[] { "PlanetaryBattles", "Mode1", "Blast", "SpaceBattle" },

		LiveIndirectLight = true,
		AreaEnvironments = true,

		// The core wraps the controller: which a door places depends on whether it can be locked to a team.
		DoorController = new Frostbite.Levels.DoorController(
			new[] { "gameplay/gamemodes/shared/doors/pf_automaticdoor_core", "gameplay/gamemodes/shared/doors/pf_automaticdoor_controller" },
			LeftLeaf: -1467831627, RightLeaf: -769738674, LeftDistance: -1015536881, RightDistance: -297181580,
			AlongX: -739750147, AlongY: -928313764, AlongZ: -818160449,
			Team: -1074593195, OneWay: -936368495, Team1Box: -1648847686, Team2Box: -1648847687, Opening: -885159058, Closing: 859702700 ),

		// Light blockers: boxes round a base's inside that keep the sun out, drawn by nothing.
		SkipShaderlessMeshes = true,

		// Colour with wear in alpha; a vehicle's own detail sheet beside its main one.
		ColorSuffixes = new[] { "cw" },
		OwnFolderMapsOverSharedWords = true,
		// Vehicles' "_rgb" is their colour when sRGB, a grime mask when linear; their "_ncs" packs normal, grey colour and
		// smoothness, the colour drawn only where nothing better is there.
		SrgbOnlyColorSuffixes = new[] { "rgb" },
		PackedSheetSuffix = "ncs",
		SuffixScores = new System.Collections.Generic.Dictionary<string, int> { ["rgb"] = 2, ["ncs"] = 0 },
		// Vehicles' hull sheets sit on their second UVs, the first tiling wear and detail.
		ShaderWords = Frostbite.Resources.ShaderWords.Default with { SheetOnSecondUv = new[] { "vehiclepreset", "vehiclespreset", "vehicles_ncs" } },

		// Its sheets' names give columns by frames ("_4x32"), or nothing.
		AtlasLayoutFromAsset = true,
		RandomSpawnFrames = true,
		// Its smoke is faint sprites made dense through alpha levels, spawned on rings.
		ParticleAlphaLevels = true,
		DrawsOwnParticles = true,
		VectorUiShapes = true,
		// Its HUD, shapes and styles lie under ui/; the seasons' and modes' own are looked up by reference.
		UiRoots = new[] { "ui/" },
		SuperSphereSpawn = true,

		// Its tonemap pass is often None, the curve applied by its filmic effects after.
		UntonemappedDrawnFilmic = true,
	};
}
