using System;
using System.Collections.Generic;
using Frostbite.Resources;

namespace Frostbite;

/// <summary>
/// The asset paths, names and limits one game follows that its files don't state.
/// The defaults do nothing game specific, so a game nobody has described loads without another game's rules.
/// </summary>
public sealed record GameConventions
{
	public static readonly GameConventions Default = new();

	// The game's text database asset path; null when the game has none.
	public string TextDatabase { get; init; }

	// Top-level folder prefixes numbered for expansions or seasons (e.g. "xp" for xp1/, "s" for s1/).
	public string[] ExpansionPrefixes { get; init; } = Array.Empty<string>();

	// Words in the paths of levels that aren't maps: a menu's, a tutorial's.
	public string[] SkippedLevelWords { get; init; } = Array.Empty<string>();

	// Level roots whose sub worlds stream in by story rather than by AutoLoad.
	public string[] CampaignLevelRoots { get; init; } = Array.Empty<string>();

	// Folder holding game-mode-specific assets, whose next segment names the mode.
	public string GameModeAssetRoot { get; init; }

	// Spawn game mode preferred over others when a level contains spawns for multiple modes.
	public string PreferredSpawnGameMode { get; init; }

	// Regex matching a capture point prefab name, with capture group 1 giving the flag label.
	public string CapturePointPrefabPattern { get; init; }

	// Words in a moving mesh's name that mark a capture point's flag cloth.
	public string[] CaptureFlagMeshWords { get; init; } = Array.Empty<string>();

	// Display names for team factions, indexed by faction id.
	public string[] FactionNames { get; init; } = Array.Empty<string>();

	// File name prefixes of static meshes that float on water.
	public string[] FloatingMeshPrefixes { get; init; } = Array.Empty<string>();

	// ANT hip-fire chooser names by weapon class enum name, and the sprint delta chooser name.
	public IReadOnlyDictionary<string, string> FireChoosers { get; init; } = new Dictionary<string, string>();
	public string SprintChooser { get; init; }

	// Textures made from data can't be evicted, so a game with large levels caps what they load.
	// A texture keeps full size under a full size root or with a full size word in its path; terrain words get the terrain size;
	// anything else gets the largest texture size. A size is a square's side: another shape may hold as much.
	public int MaxTextureSize { get; init; } = int.MaxValue;
	public int TerrainTextureSize { get; init; } = int.MaxValue;
	public string[] FullSizeTextureRoots { get; init; } = Array.Empty<string>();
	public string[] FullSizeTextureWords { get; init; } = Array.Empty<string>();
	public string[] TerrainTextureWords { get; init; } = Array.Empty<string>();

	// Meshes held as weapons: their glass is a sight's lens, and their material databases are the weapons'.
	public string[] WeaponRoots { get; init; } = Array.Empty<string>();

	// A sight glass mask: the clear aperture in blue, smudges and scratches in red. Null draws lenses as other materials.
	public string LensMask { get; init; }

	// Meshes whose colour map is their material's ColorMask, their Diffuse being a camo mask.
	public string[] ColorMaskRoots { get; init; } = Array.Empty<string>();

	// The bundles whose shaders draw what comes with no level (characters, what they wear and hold). A game that has any
	// has its meshes' textures and shaders looked for by the bundle each is in: a level's, or one of its own.
	public string[] SharedShaderBundles { get; init; } = Array.Empty<string>();

	public ShaderWords ShaderWords { get; init; } = ShaderWords.Default;

	// Meshes whose shader graphs aren't read for glass, cut-out and shadow sections.
	public string[] NoShaderGraphRoots { get; init; } = Array.Empty<string>();

	// Whether glass in placed meshes breaks out pane by pane, and the meshes whose glass doesn't: held, worn or driven ones.
	public bool BreakableGlass { get; init; }
	public string[] UnbreakableGlassRoots { get; init; } = Array.Empty<string>();

	// Whether a mesh whose materials name no shader is left out: the game only casts shadows with it.
	public bool SkipShaderlessMeshes { get; init; }

	// The shader parameters that name a material's colour map, first to last; one whose name ends in the first is next best.
	public string[] ColorMapParameters { get; init; } = { "Diffuse", "DiffuseAlpha", "TextureDiffuse", "DiffuseMap" };

	// A placed mesh's packed specular map: the texture suffix and shader parameter that name it, and the channel holding its
	// smoothness (0 red, 1 green, 2 blue). No suffix leaves placed meshes at one roughness.
	public string SmoothnessMapSuffix { get; init; }
	public string SmoothnessMapParameter { get; init; }
	public int SmoothnessChannel { get; init; }

	// Whether that map holds occlusion in red and metalness in blue as well.
	public bool SmoothnessMapHoldsSurface { get; init; }

	// How much a texture suffix says it's a section's own map, over the shared table, when picking by name.
	public IReadOnlyDictionary<string, int> SuffixScores { get; init; } = new Dictionary<string, int>();

	// Texture suffixes beyond the shared table that name a colour map.
	public string[] ColorSuffixes { get; init; } = Array.Empty<string>();

	// A map in a folder the mesh's own path runs through is the mesh's, even when its name holds a word that marks shared
	// detail textures elsewhere.
	public bool OwnFolderMapsOverSharedWords { get; init; }

	// Colour suffixes that name a colour map only when it's stored as sRGB; stored linear they're masks.
	public string[] SrgbOnlyColorSuffixes { get; init; } = Array.Empty<string>();

	// The suffix of a section's packed sheet: normal in red and green, grey colour in blue, smoothness in alpha.
	public string PackedSheetSuffix { get; init; }

	// Particle sheets' frame grids from their assets' column and frame counts, not their names.
	public bool AtlasLayoutFromAsset { get; init; }

	// Tonemap method 0 (None) leaves the curve to later passes: drawn filmic, not linear.
	public bool UntonemappedDrawnFilmic { get; init; }

	// Particles that start on a random frame of their sheet: drawn as a few emitters each on its own frame.
	public bool RandomSpawnFrames { get; init; }

	// Particle sprites' alpha taken through the emitter's alpha levels over life.
	public bool ParticleAlphaLevels { get; init; }

	// Particles drawn by FrostbiteParticles, not s&box's sprite renderer: each on its own frame, its alpha levels applied.
	public bool DrawsOwnParticles { get; init; }

	// UI shape elements (vector shape assets, rectangles, lines) drawn from their own data, not left empty.
	public bool VectorUiShapes { get; init; }

	// Particles spawned on a super sphere's shell, moving out along it when nothing else sets their direction.
	public bool SuperSphereSpawn { get; init; }

	// Whether an emitter without a lifetime of its own goes on for good, though it isn't said to repeat.
	public bool EndlessEmitters { get; init; }

	// Whether the distance fog thickens along its environment's curve, up to where that ends, rather than evenly.
	public bool FogFollowsCurve { get; init; }

	// Whether light is mapped to the display by the engine's own film curve (see DisplayGrade), rather than the scene's nearest to it.
	public bool BakesFilmCurve { get; init; }

	// Skeletons found by folder as well as by name; shared rigs preferred and first person ones passed over when bone counts tie.
	public string[] SkeletonRoots { get; init; } = Array.Empty<string>();
	public string[] PreferredSkeletonPaths { get; init; } = Array.Empty<string>();
	public string[] AvoidedSkeletonWords { get; init; } = Array.Empty<string>();

	// Where the levels whose animation sets carry the soldiers' and weapons' controllers are.
	public string[] AnimationSetRoots { get; init; } = Array.Empty<string>();

	// What sound assets' references are looked up under; the default looks through every asset.
	public string[] SoundRoots { get; init; } = { "" };

	// The asset holding the game's default language; without it, a line in several plays in the first it lists.
	public string AudioSystem { get; init; }

	// Folders whose sound waves are the characters' voices, each a line with its takes.
	public string[] SpeechFolders { get; init; } = Array.Empty<string>();

	// Where UI assets (widgets, screens, flow graphs, texture mappings) are looked for; the default looks through every asset.
	public string[] UiRoots { get; init; } = { "" };

	// Font mapping collections whose aliases win over others', such as the one for the text's language.
	public string[] UiFontCollections { get; init; } = Array.Empty<string>();

	// Damage a level's breakable piece takes per point of the health the game gives it.
	public float DestructibleDamagePerHealth { get; init; } = 1;

	// Whether a hit's damage to a level's explosive props is scaled by the level's material grid, for the material of
	// the round that dealt it against the prop's.
	public bool MaterialGridDamage { get; init; }

	// What a rocket's blast hits with, by its place in a level's material grid: a blast that isn't the game's counts as one.
	public int BlastMaterial { get; init; } = -1;

	// The surface each of the game's numbered materials steps and sounds like, by the engine's name for it; those left out are the
	// default one, which is concrete's.
	public IReadOnlyDictionary<int, string> MaterialSurfaces { get; init; }

	// Which of those materials are leaves, which stop shots but not what brushes through them.
	public IReadOnlyCollection<int> LeafMaterials { get; init; } = Array.Empty<int>();

	// Whether a prop with a wreck standing in for it (a car blown up whole, say) keeps its sturdy pieces at their last
	// state rather than leave holes.
	public bool WreckHoldsPieces { get; init; }

	// A scale on the sun flare, for flare shaders that brighten their textures by a constant their files don't hold.
	public float SunFlareIntensity { get; init; } = 1;

	// What the game calls the events a map's logic plays out, such as a building coming down.
	public string LevelEventsTitle { get; init; } = "Level Events";

	// The game modes a level is read for, most wanted first; a level with none of them is read for its first mode.
	public string[] PreferredGameModes { get; init; } = Array.Empty<string>();

	// What a level's sub worlds can be split by besides its game mode (the time of day, who hosts the match), by the name the
	// level's description gives it, and the option levels are read for: sub worlds for the others aren't read. A level without
	// the option is read for its first; an empty one stands for none of them.
	public IReadOnlyDictionary<string, string> LevelOptions { get; init; } = new Dictionary<string, string>();

	// Whether levels are lit indirectly by light probes that look round them while they're played, in place of flat ambient
	// light with bounces under cover.
	public bool LiveIndirectLight { get; init; }

	// Whether the areas of a level that have environments of their own, its interiors say, switch to them.
	public bool AreaEnvironments { get; init; }

	// The prefabs that work the levels' automatic doors, where they aren't all wired up by their own.
	public Frostbite.Levels.DoorController DoorController { get; init; }

	// Whether levels are split into layers (LayerData, placed by LayerReferenceObjectData), whose objects the level itself
	// can list by pointer, and place single objects and prefabs by ObjectReferenceObjectData and the prefab references.
	public bool LevelLayers { get; init; }

	// Whether something a level's logic has a spawn event for isn't there until the logic spawns it: a mission's props,
	// one of the states a place goes through.
	public bool SpawnsWait { get; init; }

	// Whether a sub world the level doesn't load on its own is read when it is for the level's game mode: its inclusion
	// settings name the mode, it holds sub worlds whose do, or the level's logic spawns it for the mode.
	public bool GameModeSubWorlds { get; init; }

	// Entities that place a soldier spawn by their own transform, besides character spawn references.
	public string[] SpawnEntityTypes { get; init; } = Array.Empty<string>();

	// Sub worlds a level loads that aren't part of the playable map (a menu room), by the end of their name.
	public string[] SkippedSubWorldEndings { get; init; } = Array.Empty<string>();

	// Sub worlds holding one of a level's weathers, which the game picks between as it starts, by a word in the end of their
	// name, the preferred first: the level loads the one weather that ranks best.
	public string[] WeatherSubWorldWords { get; init; } = Array.Empty<string>();

	// Whether a level whose every environment is switched starts in its fullest one alone, the others being its zones' (an
	// interior without the sun, say), rather than in all of them laid over each other.
	public bool SwitchedEnvironmentsStartAlone { get; init; }

	public static bool Under( string name, string[] roots )
	{
		foreach ( var root in roots )
			if ( name.StartsWith( root, StringComparison.OrdinalIgnoreCase ) ) return true;
		return false;
	}

	public static bool Mentions( string name, string[] words )
	{
		foreach ( var word in words )
			if ( name.Contains( word, StringComparison.OrdinalIgnoreCase ) ) return true;
		return false;
	}

	public string Expansion( string assetName ) => AssetPaths.Expansion( assetName, ExpansionPrefixes );
	public string WithoutExpansion( string assetName ) => AssetPaths.WithoutExpansion( assetName, ExpansionPrefixes );

	public int MaxSizeFor( string assetName )
	{
		var path = WithoutExpansion( assetName );
		if ( Under( path, FullSizeTextureRoots ) || Mentions( path, FullSizeTextureWords ) ) return int.MaxValue;
		return Mentions( path, TerrainTextureWords ) ? TerrainTextureSize : MaxTextureSize;
	}

	public bool IsWeapon( string meshName ) => Under( WithoutExpansion( meshName ), WeaponRoots );
}
