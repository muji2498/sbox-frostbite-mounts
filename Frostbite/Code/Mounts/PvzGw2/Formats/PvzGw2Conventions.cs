using System.Collections.Generic;
using Frostbite;

namespace FrostbiteMounts.PvzGw2;

/// <summary>
/// What Plants vs. Zombies Garden Warfare 2 follows that its files don't state.
/// </summary>
static class PvzGw2Conventions
{
	// Built per mount: hot reload keeps static fields, so a stored instance would keep an older build's values.
	public static GameConventions Value => new()
	{
		TextDatabase = "localization/us_loc",
		// The title screen's backdrop.
		SkippedLevelWords = new[] { "level_fe_splash" },

		// Levels load hundreds of textures and keep them: what's seen up close keeps full size, terrain layers tiled at your feet more.
		MaxTextureSize = 512,
		TerrainTextureSize = 1024,
		FullSizeTextureRoots = new[] { "characters/", "gameplay/", "ui/" },
		TerrainTextureWords = new[] { "terrain" },

		// Every body, hat and weapon is an unlock with a bundle to itself.
		SharedShaderBundles = new[] { "gameplay/kits/bundling/characterssharedbundleasset", "gameplay/weapons/bundling/weaponssharedbundleasset", "ui/bundling/coopsharedbundleasset" },

		// The maps of its physically based shaders: colour, then occlusion, smoothness and metalness in one (_asm).
		ColorMapParameters = new[] { "Color", "Diffuse" },
		ColorSuffixes = new[] { "color" },
		SmoothnessMapSuffix = "asm",
		SmoothnessMapParameter = "ASM",
		SmoothnessChannel = 1,
		SmoothnessMapHoldsSurface = true,

		SoundRoots = new[] { "sound/" },
		SpeechFolders = new[] { "sound/vo/" },
		AudioSystem = "sound/audiosystem",
		UiRoots = new[] { "ui/", "_pvz/ui/" },

		// Garden Ops maps hold every mode's layout; Turf Takeover and Herbal Assault maps have the one.
		PreferredGameModes = new[] { "TeamVanquishLarge0", "GnGLarge0", "HerbalAssaultLarge0", "FreeRoam" },
		LevelOptions = new Dictionary<string, string> { ["TOD"] = "Day", ["HostedMode"] = "ServerHosted", ["UnofficialGameMode"] = "", ["ZDebugMode"] = "" },
		// Their gardens, and the hubs' rooms, stream in as players get to them.
		CampaignLevelRoots = new[] { "levels/level_rush_", "levels/level_herb_", "levels/level_fe_", "levels/level_hub_" },
		// The hubs load both of their times of day, and pick between them as they start.
		SkippedSubWorldEndings = new[] { "/night", "_night", "/night_plantclassareas" },
		LevelLayers = true,
		SwitchedEnvironmentsStartAlone = true,
		SpawnEntityTypes = new[] { "AlternateSpawnEntityData" },

		AtlasLayoutFromAsset = true,
		RandomSpawnFrames = true,
		ParticleAlphaLevels = true,
		DrawsOwnParticles = true,
		SuperSphereSpawn = true,
		EndlessEmitters = true,
		FogFollowsCurve = true,
		BakesFilmCurve = true,
		SpawnsWait = true,
	};
}
