using System;
using System.Collections.Generic;
using System.Linq;

namespace FrostbiteMounts;

/// <summary>
/// What a level's lightmap bake made.
/// </summary>
public sealed class FrostbiteBakeManifest
{
	public float LuxelSize { get; set; }
	public string Indices { get; set; }
	public string Strengths { get; set; }
	public string Irradiance { get; set; }
	public string Direction { get; set; }
	public List<BakedModel> Models { get; set; } = new();
	public List<BakedLight> Lights { get; set; } = new();
	public List<BakedProbes> Probes { get; set; } = new();

	/// <summary>
	/// A DDGI volume's probes, baked in place of a lightmap.
	/// </summary>
	public BakedIndirect Indirect { get; set; }

	public sealed class BakedIndirect
	{
		public float X { get; set; }
		public float Y { get; set; }
		public float Z { get; set; }
		public float[] Mins { get; set; }
		public float[] Maxs { get; set; }
		public int ProbeDensity { get; set; }
		public float NormalBias { get; set; }
		public float ViewBias { get; set; }
		public int BakeVersion { get; set; }
		public string Irradiance { get; set; }
		public string Distance { get; set; }
		public string Relocation { get; set; }
	}

	public sealed class BakedModel
	{
		public int Key { get; set; }
		public string Model { get; set; }
		public float X { get; set; }
		public float Y { get; set; }
	}

	public sealed class BakedLight
	{
		public int Key { get; set; } = -1;
		public bool Sun { get; set; }
		public int Index { get; set; }
	}

	public sealed class BakedProbes
	{
		public float X { get; set; }
		public float Y { get; set; }
		public float Z { get; set; }
		public float[] Mins { get; set; }
		public float[] Maxs { get; set; }
		public string Texture { get; set; }
		public string IndicesTexture { get; set; }
		public string ScalarsTexture { get; set; }
		public float AtlasZScale { get; set; }
		public float AtlasZOffset { get; set; }
		public int Handshake { get; set; }
		public int Priority { get; set; }
	}
}

public sealed class FrostbiteBaked : Component
{
	[Property] public int Mesh { get; set; } = -1;
	[Property] public int Light { get; set; } = -1;
}

/// <summary>
/// Lights a level from its bake.
/// </summary>
public sealed class FrostbiteLightmap : Component
{
	[Property] public string Manifest { get; set; }

	/// <summary>
	/// Where the level is played: what's baked, and where its probes go.
	/// </summary>
	[Property] public BBox Area { get; set; }

	// Set while the editor bakes a level, so the bake doesn't start from the last one.
	public static bool Suspended { get; set; }

	// Inches. Smaller props don't fit one lightmap; they're lit from its probes.
	public const float SmallestBaked = 200;

	// A game mode's build of a level places other meshes, so it's baked apart, in a folder of its own.
	public static string FolderOf( string mount, string levelName, string gameMode = null ) =>
		$"lightmaps/{mount}/{levelName[(levelName.LastIndexOf( '/' ) + 1)..]}" + (gameMode is null ? "" : $"/{gameMode}");

	/// <summary>
	/// Whether the level has been baked, or is being.
	/// </summary>
	internal bool Baked => Suspended || HasBake;

	bool HasBake => !string.IsNullOrEmpty( Manifest ) && FileSystem.Mounted.FileExists( Manifest );

	protected override void OnStart()
	{
		if ( Suspended || !HasBake ) return;
		try { Apply( Json.Deserialize<FrostbiteBakeManifest>( FileSystem.Mounted.ReadAllText( Manifest ) ) ); }
		catch ( Exception e ) { Log.Warning( $"Frostbite: couldn't apply the bake {Manifest}: {e.Message}" ); }
	}

	// The meshes the bake lit, by their keys.
	Dictionary<int, FrostbiteBakeManifest.BakedModel> _models;

	/// <summary>Gives a mesh its place in the bake, if it's lit from one and that has the mesh.</summary>
	internal bool Light( FrostbiteBaked mesh )
	{
		if ( _models is null || mesh.Mesh < 0 || !_models.TryGetValue( mesh.Mesh, out var model ) ) return false;
		if ( mesh.Components.Get<ModelRenderer>() is not { } renderer || renderer.Model?.Name != model.Model ) return false;
		renderer.LightmapOffset = new Vector2( model.X, model.Y );
		return true;
	}

	void Apply( FrostbiteBakeManifest bake )
	{
		if ( bake is null ) return;
		if ( bake.Indirect is { } indirect ) { ApplyIndirect( indirect ); return; }
		var textures = new[] { bake.Indices, bake.Strengths, bake.Irradiance, bake.Direction }.Select( t => Texture.Load( t ) ).ToArray();
		if ( textures.Any( t => t is null || t.IsError ) ) { Log.Warning( $"Frostbite: {Manifest} is missing textures; rebake the level" ); return; }

		Scene.LightingMode = SceneLightingMode.Lightmap;
		var lightmap = Scene.Lightmap;
		lightmap.LuxelSize = bake.LuxelSize;
		lightmap.Textures = new LightmapTextures( textures[0], textures[1], textures[2], textures[3] );

		var baked = Scene.GetAllComponents<FrostbiteBaked>().ToList();
		_models = bake.Models.ToDictionary( m => m.Key );
		int placed = baked.Count( Light );
		int mismatched = _models.Count - placed - (Components.Get<FrostbiteStreaming>()?.Later.Count( _models.ContainsKey ) ?? 0);

		// In a lightmapped scene what isn't lightmapped is lit from the probes, and a live light reaches neither. The sun keeps live shadows for what moves.
		var lights = baked.Where( b => b.Light >= 0 ).ToDictionary( b => b.Light );
		var sun = Scene.GetAllComponents<DirectionalLight>().FirstOrDefault();
		foreach ( var light in bake.Lights )
		{
			if ( light.Sun && sun is not null )
			{
				sun.BakeLightIndex = light.Index;
				sun.MixedShadows = true;
			}
			else if ( !light.Sun && lights.TryGetValue( light.Key, out var b ) && b.Components.Get<Light>() is { } target )
				target.BakeLightIndex = light.Index;
		}

		foreach ( var p in bake.Probes )
		{
			var go = new GameObject( GameObject, true, "Light Probes" );
			go.Flags |= GameObjectFlags.NotSaved;
			go.WorldPosition = new Vector3( p.X, p.Y, p.Z );
			var volume = go.Components.Create<LightProbeVolume>( false );
			volume.Bounds = new BBox( new Vector3( p.Mins[0], p.Mins[1], p.Mins[2] ), new Vector3( p.Maxs[0], p.Maxs[1], p.Maxs[2] ) );
			volume.Texture = Texture.Load( p.Texture );
			volume.IndicesTexture = Texture.Load( p.IndicesTexture );
			volume.ScalarsTexture = Texture.Load( p.ScalarsTexture );
			volume.AtlasZScale = p.AtlasZScale;
			volume.AtlasZOffset = p.AtlasZOffset;
			volume.Handshake = p.Handshake;
			volume.Priority = p.Priority;
			volume.Enabled = true;
		}
		Log.Info( $"Frostbite: lit from {Manifest}: {placed} models lightmapped" + (mismatched > 0 ? $", {mismatched} not found (rebake the level)" : "") );
	}

	// The sun and lamps stay live; the probes add their bounce over the flat ambient, which still lights past the volume's edge.
	void ApplyIndirect( FrostbiteBakeManifest.BakedIndirect bake )
	{
		var textures = new[] { bake.Irradiance, bake.Distance, bake.Relocation }.Select( t => string.IsNullOrEmpty( t ) ? null : Texture.Load( t ) ).ToArray();
		// Without relocation the probes stay on their grid.
		if ( textures[..2].Any( t => t is null || t.IsError ) ) { Log.Warning( $"Frostbite: {Manifest} is missing textures; rebake the level" ); return; }

		var go = new GameObject( GameObject, true, "Indirect Light" );
		go.Flags |= GameObjectFlags.NotSaved;
		go.WorldPosition = new Vector3( bake.X, bake.Y, bake.Z );
		var volume = go.Components.Create<IndirectLightVolume>( false );
		volume.Bounds = new BBox( new Vector3( bake.Mins[0], bake.Mins[1], bake.Mins[2] ), new Vector3( bake.Maxs[0], bake.Maxs[1], bake.Maxs[2] ) );
		volume.ProbeDensity = bake.ProbeDensity;
		volume.NormalBias = bake.NormalBias;
		volume.ViewBias = bake.ViewBias;
		volume.BakeVersion = bake.BakeVersion;
		volume.IrradianceTexture = textures[0];
		volume.DistanceTexture = textures[1];
		if ( textures[2] is { IsError: false } relocation ) volume.RelocationTexture = relocation;
		volume.Enabled = true;
		var counts = volume.ProbeCounts;
		Log.Info( $"Frostbite: lit from {Manifest}: {counts.x}x{counts.y}x{counts.z} indirect light probes" );
	}
}
