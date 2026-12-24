using System.Collections.Generic;
using Frostbite;

namespace FrostbiteMounts.Bf4;

/// <summary>
/// What Battlefield 4 follows that its files don't state.
/// </summary>
static class Bf4Conventions
{
	// The materials that things and the ground are made of, by what their small impacts look like (fx_impact_s_gravel, say). Concrete,
	// stone, tarmac and plaster are the default surface; vehicles' armours are all metal.
	static IReadOnlyDictionary<int, string> Surfaces
	{
		get
		{
			var surfaces = new Dictionary<int, string>();
			void Add( string surface, params int[] materials )
			{
				foreach ( int material in materials ) surfaces[material] = surface;
			}
			Add( "metal", 3, 34, 35, 36, 38, 39, 40, 41, 42, 43, 44, 47, 48, 94, 96, 97, 115, 121, 130, 132, 152, 160, 162, 170, 171, 202, 213 );
			Add( "metal.sheet", 4, 93, 95 );
			Add( "wood", 12, 87 );
			Add( "glass", 9, 173, 212 );
			Add( "plastic", 8, 206 );
			Add( "plastic.sheet", 137 );
			Add( "ceramic", 148 );
			Add( "cardboard", 91, 200 );
			Add( "fabric", 14, 92, 116, 174 );
			Add( "flesh", 64, 65, 89, 151, 161 );
			Add( "dirt", 10, 11, 18, 133, 167 ); // gravel, sand, mud, dirt and snow
			Add( "grass", 15, 19, 20, 101, 131, 168, 198 ); // foliage and leaves too
			Add( "water", 17, 117 );
			return surfaces;
		}
	}

	// Built per mount: hot reload keeps static fields, so a stored instance would keep an older build's values.
	public static GameConventions Value => new()
	{
		TextDatabase = "localization/fs_us_loc",
		ExpansionPrefixes = new[] { "xp" },
		SkippedLevelWords = new[] { "frontend" },
		CampaignLevelRoots = new[] { "levels/sp/" },
		GameModeAssetRoot = "gameplay/gamemodes/",
		PreferredSpawnGameMode = "conquest",
		SpawnEntityTypes = new[] { "AlternateSpawnEntityData" },
		CapturePointPrefabPattern = @"capturepointprefab_bf4_([a-z])(_|$)",
		CaptureFlagMeshWords = new[] { "flagconquest" },
		FactionNames = new[] { "US", "RU", "CN" },
		FloatingMeshPrefixes = new[] { "rhib", "pbl", "jetski" },
		FireChoosers = new Dictionary<string, string>( System.StringComparer.OrdinalIgnoreCase )
		{
			["WeaponType_Rifle"] = "Wep_AdditativeFireChooser",
			["WeaponType_LMG"] = "Wep_AdditativeFireChooser",
			["WeaponType_Pistol"] = "Wep_PistolFireChooser",
			["WeaponType_SniperRifle"] = "Wep_SniperFireChooser",
			["WeaponType_Shotgun"] = "Wep_ShotgunFireChooser",
			["WeaponType_AT"] = "Wep_ATFireChooser",
		},
		SprintChooser = "Wep_SprintDeltaChooser",

		// Levels load hundreds of textures and keep them: what's seen up close keeps full size, terrain layers tiled at your feet more.
		MaxTextureSize = 512,
		TerrainTextureSize = 1024,
		FullSizeTextureRoots = new[] { "gameplay/", "characters/", "ui/" },
		FullSizeTextureWords = new[] { "panoram" },
		TerrainTextureWords = new[] { "terrain" },

		WeaponRoots = new[] { "gameplay/weapons/", "gameplay/gadgets/" },
		LensMask = "gameplay/weapons/textures/scopeglassround_d",

		ColorMaskRoots = new[] { "characters/" },

		// Weapons, gadgets and pickups have no windows.
		NoShaderGraphRoots = new[] { "gameplay/" },
		BreakableGlass = true,
		UnbreakableGlassRoots = new[] { "gameplay/", "characters/", "vehicles/" },

		// The world's _s is its shaders' SpecSmooth: specular intensity in red, smoothness in green. Guns pack theirs differently.
		SmoothnessMapSuffix = "s",
		SmoothnessMapParameter = "SpecSmooth",
		SmoothnessChannel = 1,

		// _cm is the colour map on soldiers: their _d is a packed mask map.
		SuffixScores = new Dictionary<string, int> { ["cm"] = 3 },

		AnimationSetRoots = new[] { "levels/mp/" },
		SoundRoots = new[] { "sound/", "xp" },
		AudioSystem = "sound/audiosystem",
		SpeechFolders = new[] { "sound/vo/" },
		UiRoots = new[] { "ui/" },
		UiFontCollections = new[] { "ui/static/fontcollection_en_fontmapcollectionwin32" },

		DestructibleDamagePerHealth = 100,
		MaterialGridDamage = true,
		BlastMaterial = 78,
		MaterialSurfaces = Surfaces,
		LeafMaterials = new[] { 19, 101 },
		WreckHoldsPieces = true,
		SunFlareIntensity = 2,

		LevelEventsTitle = "Levolution",

		// Conquest's layout, large then small.
		PreferredGameModes = new[] { "ConquestLarge0", "ConquestSmall0" },
	};
}
