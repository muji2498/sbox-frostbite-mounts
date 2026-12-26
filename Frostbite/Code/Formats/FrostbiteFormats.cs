using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Dxbc;
using Frostbite.Ebx;
using Frostbite.FileSystem;
using Frostbite.Levels;
using Frostbite.Resources;

namespace Frostbite;

/// <summary>
/// The readers for one game's file formats.
/// </summary>
public sealed record FrostbiteFormats
{
	public Func<IGameFileSource, IFrostbiteFileSystem> FileSystem { get; init; }
	public IMeshSetReader Mesh { get; init; }
	public ITextureReader Texture { get; init; }
	public IMaterialSource Materials { get; init; }

	// Null where the light baked for the game's levels isn't read.
	public IBakedLightReader BakedLight { get; init; }

	public TerrainTreeLayout TerrainTree { get; init; } = new();

	// Null where the shaders that draw the layers of the game's terrains aren't read.
	public ITerrainCombinationReader TerrainCombinations { get; init; }

	// Null where what's drawn over the game's terrains isn't read.
	public ITerrainDecalReader TerrainDecals { get; init; }

	// Null where what's scattered over the game's terrains isn't read.
	public ITerrainScatterReader TerrainScatter { get; init; }

	// Null where what the game's objects collide as isn't read.
	public ICollisionReader Collision { get; init; }

	// Null where how the game's buildings come apart isn't read.
	public IStructureReader Structures { get; init; }
}

public interface IBakedLightReader
{
	// The grids of probes the light was baked into, those that count over others first; none where the asset holds no light.
	IReadOnlyList<BakedProbeGrid> ReadProbes( AssetDatabase db, LevelBakedLight baked );
	// The light baked onto the meshes' surfaces; null where the asset holds none.
	LevelLightmap ReadLightmap( AssetDatabase db, LevelBakedLight baked );
	// The names of the pictures its rooms reflect, in the order the level lists the rooms.
	IReadOnlyList<string> ReadReflections( AssetDatabase db, LevelBakedLight baked );
}

public interface IMeshSetReader
{
	MeshSet Read( byte[] data, byte[] resMeta );
}

public interface ITextureReader
{
	uint ResType { get; }
	TextureResource Read( byte[] data );
}

/// <summary>
/// A material's colour or emission recipe, sampled from its textures.
/// </summary>
public sealed record MaterialRecipe( Vector3 Scale, IReadOnlyList<MaterialRecipeTap> Taps );

public sealed record MaterialRecipeTap( string Texture, int Source, Vector4 U, Vector4 V, int[] Channel, float[] Mean, Vector3 MeanRgb, Vector3 Weight, bool Linear );

/// <summary>
/// A mesh's glow driven by sequence shader values: the base glow with all driven values at zero, and each value's linear
/// contribution along its first three components.
/// </summary>
public sealed record DrivenGlow( Vector3 Base, Dictionary<string, (Vector3 X, Vector3 Y, Vector3 Z)> Deltas );

public interface IMaterialSource
{
	// With variation, as the object variation of that name hash draws it. One that takes some of its look from the ground
	// it stands on does so from ground of a linear colour, where that's given.
	IMeshMaterials Open( AssetDatabase db, string meshName, bool isWeapon, Action<string> log, uint variation = 0, Vector3? ground = null );

	// Opens what a level's meshes are drawn with, before any of them load.
	void LoadShaders( AssetDatabase db, string level ) { }

	// Opens what a mesh is drawn with where that's in another level's shaders.
	void LoadShadersOf( AssetDatabase db, string meshName ) { }

	// The resources Open reads for a mesh, so that they can be read ahead.
	IEnumerable<ResAssetInfo> Reads( AssetDatabase db, string meshName ) => Array.Empty<ResAssetInfo>();

	// The textures a terrain's layers are drawn with, by how many of its layer combinations use each, where the source
	// keeps them with the terrain rather than in its shader graphs.
	Dictionary<string, int> TerrainTextures( AssetDatabase db, string terrainName ) => new();

	// The pass that draws a set of a terrain's layers, by its shader's name: from afar, or what's added close to the camera.
	SurfacePass TerrainPass( AssetDatabase db, string shader, bool near ) => null;

	// The pass that draws one of a terrain's decals, by its shader's name.
	SurfacePass DecalPass( AssetDatabase db, string shader ) => null;

	// The pass that draws one of a terrain's rivers or lakes, by its shader's name.
	SurfacePass WaterPass( AssetDatabase db, string shader ) => null;

	// The pass that says how thickly things grow on a set of a terrain's layers, or how much a decal keeps from growing
	// through it, by its shader's name.
	SurfacePass ScatterPass( AssetDatabase db, string shader ) => null;

	// The textures a compiled shader graph samples, including shared maps.
	IEnumerable<string> ShaderTextures( AssetDatabase db, string shader ) => Array.Empty<string>();

	// What names the shader a mesh's material is drawn with: the material, or the object variation's that replaces it.
	EbxObject DrawnMaterial( AssetDatabase db, string meshName, int materialId, uint variation = 0 )
	{
		var mesh = db.Ebx.ContainsKey( meshName ) ? db.GetPartition( meshName ) : null;
		var list = mesh?.Root?.GetArray( "Materials" );
		return list is not null && materialId >= 0 && materialId < list.Count ? EbxObject.From( list[materialId] ) : null;
	}

	// Whether a mesh's material names no shader to draw it with.
	bool Shaderless( AssetDatabase db, string meshName, int materialId, uint variation = 0 ) =>
		DrawnMaterial( db, meshName, materialId, variation ) is { } material
		&& material["Shader"] is EbxObject shader && shader["Shader"] is not EbxPointer { External: not null } and not EbxPointer { Internal: not null }
		&& material["ShaderInstance"] is not EbxPointer { External: not null } and not EbxPointer { Internal: not null }
		&& string.IsNullOrEmpty( shader["SurfaceShaderName"] as string );

	// Whether an object variation of a level's draws a mesh with other shaders than its own.
	bool Redraws( AssetDatabase db, string levelFolder, string meshName, uint variation ) => false;

	// Whether a mesh, as that object variation draws it, shows the level's movie.
	bool ShowsMovie( AssetDatabase db, string meshName, uint variation ) => false;

	// Whether placed meshes' compiled shader graphs can be read for what they draw, their glow say.
	bool ReadsShaderGraphs => false;

	// The glow an object variation gives a mesh's glowing material; null when it leaves the material's.
	Vector3? VariationGlow( AssetDatabase db, string levelFolder, string meshName, uint variation ) => null;

	// How a mesh's glow responds to sequence-driven shader values; null when none of them drive its glow.
	DrivenGlow DrivenGlow( AssetDatabase db, string levelFolder, string meshName, uint variation, IEnumerable<string> valueNames ) => null;

	// Shader parameter names of a mesh's first material, keyed by their name hash.
	Dictionary<uint, string> ShaderValueNames( AssetDatabase db, string meshName ) => new();

	// The first texture sampled by a mesh's first material's shader graph, if any.
	string ShaderValueMask( AssetDatabase db, string meshName ) => null;

	// Diffuse textures named by a level's variation databases, keyed by the caller's index for each variation hash.
	Dictionary<int, string> VariationDiffuses( AssetDatabase db, string levelFolder, IReadOnlyDictionary<long, int> wanted ) => new();
}

/// <summary>Which of the textures a material's parameters name are the maps it's drawn with.</summary>
public static class NamedMaps
{
	public static string Color( Dictionary<string, string> named, GameConventions conventions ) => Of( named, conventions.ColorMapParameters );
	public static string Normal( Dictionary<string, string> named ) => Of( named, "Normal", "TextureNormal", "NormalMap" );

	/// <summary>The texture of the first parameter there is, else of one whose name ends in the first name.</summary>
	public static string Of( Dictionary<string, string> named, params string[] names )
	{
		foreach ( var name in names )
			if ( named.TryGetValue( name, out var texture ) ) return texture;
		var suffix = names[0];
		return named.Where( kv => kv.Key.EndsWith( suffix, StringComparison.OrdinalIgnoreCase ) && !kv.Key.StartsWith( "Negative", StringComparison.OrdinalIgnoreCase ) && !kv.Key.StartsWith( "Break", StringComparison.OrdinalIgnoreCase ) && !kv.Key.StartsWith( "Destr", StringComparison.OrdinalIgnoreCase ) && !kv.Key.Contains( "Detail", StringComparison.OrdinalIgnoreCase ) )
			.OrderBy( kv => kv.Key, StringComparer.OrdinalIgnoreCase ).Select( kv => kv.Value ).FirstOrDefault();
	}
}

public interface IMeshMaterials
{
	Dictionary<string, string> Named( MeshSetSection section );

	// Textures that could be the section's maps; compiled means they're the ones its shader samples.
	List<string> Candidates( MeshSetSection section, int sectionIndex, out bool compiled );

	bool ListsSectionTextures { get; }
	// Whether its sections' compiled shader graphs can be read for what they draw, their glow say.
	bool ReadsShaderGraphs => false;
	Dictionary<string, Vector4> Vectors( MeshSetSection section ) => new();
	// The section's own pixel shader, as its level compiled it; with decal, the one that only blends it over what's
	// under it, of a section that has no other.
	SurfaceShader Shader( MeshSetSection section, int sectionIndex, bool decal ) => null;
	// Whether anything the section draws is ever seen: its own shader can drop all of it.
	bool Shows( MeshSetSection section ) => true;
	// Whether its glass is drawn by its own shader too, where that can be read.
	bool ReadsGlass => false;
	// The section's colour recipe, read from its compiled pixel shader; null when there is none.
	MaterialRecipe Recipe( MeshSetSection section, Func<string, SurfaceTexture> textures, Action<string> log ) => null;
	// The section's emission recipe and its current scale; null when it doesn't glow.
	(MaterialRecipe Recipe, Vector3 Scale)? Emission( MeshSetSection section, Func<string, SurfaceTexture> textures, Action<string> log ) => null;
}
