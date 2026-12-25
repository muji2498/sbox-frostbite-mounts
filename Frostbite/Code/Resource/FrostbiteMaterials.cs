using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Resources;

namespace FrostbiteMounts;

/// <summary>
/// Builds the materials for the sections of one mesh.
/// </summary>
sealed partial class FrostbiteMaterials
{
	public const string ShaderPath = "shaders/frostbite/frostbite_model.shader";
	public const string LensShaderPath = "shaders/frostbite/frostbite_lens.shader";
	public const string GlassShaderPath = "shaders/frostbite/frostbite_glass.shader";
	public const string FlowShaderPath = "shaders/frostbite/frostbite_waterflow.shader";
	public const string ReticleShaderPath = "shaders/frostbite/frostbite_reticle.shader";
	public const string MultiplyShaderPath = "shaders/frostbite/frostbite_multiply.shader";
	public const string ScatterShaderPath = "shaders/frostbite/frostbite_scatter.shader";

	// The resource system holds a material made in code only weakly, and a Model only caches its managed Materials
	// lazily on first access. Anchor keeps created materials alive through model construction and ties them to the
	// resulting Model via a ConditionalWeakTable so they live as long as the Model does and are freed with it.
	static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Model, List<Material>> Anchored = new();
	[ThreadStatic] static List<Material> _building;

	public static Material New( string name, string shader )
	{
		var material = Material.Create( name, shader );
		_building?.Add( material );
		return material;
	}

	public readonly struct Scope : IDisposable
	{
		readonly List<Material> _previous, _current;
		internal Scope( List<Material> previous, List<Material> current ) { _previous = previous; _current = current; }

		public Model Anchor( Model model )
		{
			if ( model is { IsValid: true } )
			{
				if ( _current.Count > 0 ) Anchored.AddOrUpdate( model, _current );
				_ = model.Materials;
			}
			return model;
		}

		public void Dispose() => _building = _previous;
	}

	public static Scope BuildScope()
	{
		var previous = _building;
		var current = new List<Material>();
		_building = current;
		return new Scope( previous, current );
	}

	public static Model Anchor( Model model, params Material[] materials )
	{
		if ( model is { IsValid: true } )
		{
			if ( materials is { Length: > 0 } ) Anchored.AddOrUpdate( model, new List<Material>( materials ) );
			_ = model.Materials;
		}
		return model;
	}

	readonly FrostbiteGameMount _host;
	readonly AssetDatabase _db;
	readonly string _meshName;
	readonly string[] _meshWords;
	// The name hash of the object variation it's drawn as; 0 for none.
	readonly uint _variation;
	readonly IMeshMaterials _sources;
	readonly HashSet<Material> _leaves = new();

	/// <summary>Whether the mesh is foliage: its colour maps with an alpha mask are its leaves' cards, drawn cut out by it.</summary>
	public bool Foliage { get; init; }

	/// <summary>Whether the mesh is one of the many scattered over a terrain's ground, whose shader stands them there.</summary>
	public bool Scattered { get; init; }

	string Shader => Scattered ? ScatterShaderPath : ShaderPath;

	/// <summary>Whether a material made here is foliage's leaves, cut out by its colour map's alpha.</summary>
	public bool IsLeaves( Material material ) => material is not null && _leaves.Contains( material );

	// A colour map whose alpha is mostly clear and varies is a mask, not a constant; one whose alpha is its
	// smoothness (_cs) isn't one.
	void CutLeaves( Material material, string texture, string suffix )
	{
		if ( !Foliage || suffix is "cs" or "cso" || TextureInfo( texture ) is not { Mean.Length: >= 4 } info ) return;
		if ( info.Mean[3] > 0.9f || info.Deviation[3] < 0.15f ) return;
		material.Set( "g_flAlphaTest", 1f );
		material.Set( "g_flSmoothnessInAlpha", 0f );
		_leaves.Add( material );
	}

	public FrostbiteMaterials( FrostbiteGameMount host, AssetDatabase db, string meshName, uint variation = 0, Vector3? ground = null )
	{
		_host = host;
		_db = db;
		_meshName = meshName;
		_variation = variation;
		_meshWords = Words( FileName( meshName ).Replace( "_mesh", "" ) );

		_sources = db.Formats.Materials.Open( db, meshName, IsWeapon, message => Log.Trace( $"{host.Title}: {message}" ), variation, ground );
	}

	/// <summary>Whether anything a section draws is ever seen.</summary>
	public bool Shows( MeshSetSection section ) => _sources.Shows( section );

	enum Role { None, Color, Normal }

	public Material Create( string name, MeshSetSection section, int sectionIndex, bool glass = false, bool window = false )
	{
		if ( IsWeapon && IsLens( section.MaterialName ) && _db.Conventions.LensMask is { } lensMask && _db.Res.ContainsKey( lensMask ) && _host.LoadTexture( lensMask ) is { } mask )
		{
			// A sight's glass: its UVs span the lens mask, not the gun's colour map.
			var lens = New( name, LensShaderPath );
			lens.Set( "g_tLens", mask );
			return lens;
		}
		// A film its game blends over what's under it (water in a drain, a distant card's smoke): its own shader gives
		// colour and coverage. Window glass has its own.
		if ( !Scattered && (!glass && !window || _sources.ReadsGlass) && Decal( name, section, sectionIndex ) is { } decal ) return decal;

		long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
		var material = New( name, glass ? GlassShaderPath : Shader );
		LoadProfile.Add( "  Material.Create", t0 );

		// The mesh variation databases name the section's maps outright.
		long t = System.Diagnostics.Stopwatch.GetTimestamp();
		var variation = _sources.Named( section );
		LoadProfile.Add( "  variation db", t );
		// A camo shader, a soldier's say: its Diffuse is a mask, the colour is the ColorMask.
		var diffuse = (UsesColorMask ? Parameter( variation, "ColorMask" ) : null) ?? Parameter( variation, "Diffuse", "DiffuseAlpha", "TextureDiffuse", "DiffuseMap" );
		if ( diffuse is not null && _host.LoadTexture( diffuse ) is { } diffuseTex )
		{
			var diffuseSuffix = Classify( diffuse ).Suffix;
			material.Set( "g_tColor", diffuseTex );
			SetPackedSnow( material, diffuse );
			SetPackedWindow( material, diffuse, window );
			material.Set( "g_flSmoothnessInAlpha", diffuseSuffix is "cs" or "cso" ? 1f : 0f );
			material.Set( "g_flAlphaTest", diffuseSuffix is "ca" ? 1f : 0f );
			CutLeaves( material, diffuse, diffuseSuffix );
			if ( Parameter( variation, "Normal", "TextureNormal", "NormalMap" ) is { } normalName ) SetNormal( material, normalName, Classify( normalName ).Suffix );
			if ( material.GetTexture( "g_tNormal" ) is null ) SetFlatNormal( material );
			// Guns' specular maps (gloss, specular, cavity) shine where the finish is worn through.
			if ( IsWeapon && Parameter( variation, "Specular" ) is { } specularName && _host.LoadTexture( specularName ) is { } specular )
			{
				material.Set( "g_tSpecular", specular );
				material.Set( "g_flSpecularMap", 1f );
			}
			if ( !IsWeapon && _db.Conventions.SmoothnessMapParameter is { } smoothnessParameter && Parameter( variation, smoothnessParameter ) is { } smoothnessName )
				SetSmoothness( material, smoothnessName );
			SetPaint( material, section, diffuse );
			// The material's own shader, once the level's are compiled, in place of what the maps above give.
			if ( !glass ) ListProgram( material, section, sectionIndex, false );
			if ( !glass && _sources.ReadsShaderGraphs ) SetEmission( material, section );
			return material;
		}

		string color = null, colorSuffix = null, normal = null, normalSuffix = null, smoothness = null;
		int normalScore = int.MinValue, smoothnessScore = int.MinValue;
		var sectionWords = Words( section.MaterialName );

		t = System.Diagnostics.Stopwatch.GetTimestamp();
		var candidates = _sources.Candidates( section, sectionIndex, out bool compiled );
		LoadProfile.Add( compiled ? "  shader graph" : "  textures near", t );
		if ( compiled && Flow( name, candidates ) is { } flow ) return flow;
		var colors = new List<(string Name, string Suffix, int Score)>();
		// Maps its neighbours share are a section's own when it lists no colour, nor maps kept with the mesh, as foliage
		// often does: beside a normal map of its own, one is detail over a colour the shader gives.
		bool shared = _sources.ListsSectionTextures && !candidates.Any( c => ClassifyOwn( c, false ).Role is var role && (role == Role.Color || role != Role.None && InMeshFolders( c )) )
			&& candidates.Any( c => SharedNearby( c ) && ClassifyOwn( c, true ).Role == Role.Color );
		foreach ( var textureName in candidates )
		{
			var (role, suffix) = ClassifyOwn( textureName, compiled || shared && SharedNearby( textureName ) );
			if ( IsSmoothnessMap( textureName, compiled ) )
			{
				int s = Score( textureName, suffix, sectionWords );
				if ( s > smoothnessScore ) { smoothness = textureName; smoothnessScore = s; }
				continue;
			}
			if ( role == Role.None ) continue;

			int score = Score( textureName, suffix, sectionWords );
			if ( role == Role.Color ) colors.Add( (textureName, suffix, score) );
			else if ( role == Role.Normal && score > normalScore ) { normal = textureName; normalSuffix = suffix; normalScore = score; }
		}

		// The best scoring colour map, passing over blend masks named like one.
		colors.Sort( ( a, b ) => b.Score.CompareTo( a.Score ) );
		if ( colors.Count > 0 ) (color, colorSuffix) = (colors[0].Name, colors[0].Suffix);
		// A layered shader (tiling _c layers beside it) takes a mostly blue _d as its mask.
		bool layered = colors.Any( c => c.Suffix == "c" );
		bool Mask( string name, string suffix ) => IsMask( name ) || (layered && suffix == "d" && IsBlue( name ));
		if ( colors.Count > 1 && Mask( color, colorSuffix ) )
		{
			foreach ( var c in colors.Skip( 1 ) )
				if ( !Mask( c.Name, c.Suffix ) ) { (color, colorSuffix) = (c.Name, c.Suffix); break; }
		}

		// A normal map that shares the colour map's stem belongs with it.
		if ( color is not null && !_sources.ListsSectionTextures )
		{
			var stem = Stem( color );
			foreach ( var textureName in candidates )
			{
				var (role, suffix) = ClassifyOwn( textureName, compiled );
				if ( role == Role.Normal && Stem( textureName ) == stem ) { normal = textureName; normalSuffix = suffix; break; }
			}
			foreach ( var textureName in candidates )
				if ( IsSmoothnessMap( textureName, compiled ) && Stem( textureName ) == stem ) { smoothness = textureName; break; }
		}

		if ( color is not null && _host.LoadTexture( color ) is { } colorTex )
		{
			material.Set( "g_tColor", colorTex );
			SetPackedSnow( material, color );
			SetPackedWindow( material, color, window );
			material.Set( "g_flSmoothnessInAlpha", colorSuffix is "cs" or "cso" ? 1f : 0f );
			material.Set( "g_flAlphaTest", colorSuffix is "ca" ? 1f : 0f );
			CutLeaves( material, color, colorSuffix );
		}

		// A packed sheet: normal in red and green, grey colour in blue, smoothness in alpha.
		var packed = colors.FirstOrDefault( c => c.Suffix == _db.Conventions.PackedSheetSuffix ).Name;
		if ( packed is not null && _host.LoadTexture( packed ) is { } packedTex )
		{
			if ( color == packed )
			{
				material.Set( "g_flPackedSnow", 3f );
				material.Set( "g_flSmoothnessInAlpha", 1f );
			}
			if ( normal is null )
			{
				material.Set( "g_tNormal", packedTex );
				material.Set( "g_flPackedAoMetal", 0f );
				material.Set( "g_flNormalInAlphaGreen", 0f );
			}
		}
		if ( normal is not null ) SetNormal( material, normal, normalSuffix );
		if ( smoothness is not null && !IsWeapon ) SetSmoothness( material, smoothness );

		if ( compiled && !glass ) SetRecipe( material, section );
		if ( !glass ) ListProgram( material, section, sectionIndex, false );
		if ( !glass && _sources.ReadsShaderGraphs ) SetEmission( material, section );

		// Nothing found: plain grey, not the error checker.
		if ( color is null || material.GetTexture( "g_tColor" ) is null ) material.Set( "g_tColor", glass ? White : Grey );
		// No normal map: flat, not the error checker's bumps.
		if ( material.GetTexture( "g_tNormal" ) is null ) SetFlatNormal( material );

		SetPaint( material, section, color );
		return material;
	}

	// Water-flow shaders scroll packed foam masks down a sheet; drawn as colour, the masks come out rainbow.
	Material Flow( string name, List<string> textures )
	{
		static bool Watery( string t ) => t.Contains( "waterwash", StringComparison.OrdinalIgnoreCase ) || t.Contains( "waterfall", StringComparison.OrdinalIgnoreCase )
			|| t.Contains( "waterfoam", StringComparison.OrdinalIgnoreCase ) || t.Contains( "water_foam", StringComparison.OrdinalIgnoreCase );
		if ( !textures.Any( Watery ) ) return null;
		var shape = textures.FirstOrDefault( t => t.EndsWith( "_m", StringComparison.OrdinalIgnoreCase ) || t.EndsWith( "_rgbm", StringComparison.OrdinalIgnoreCase ) );
		if ( shape is null ) return null;
		var foam = textures.Where( t => t != shape && Classify( t, true ).Role != Role.Normal ).ToList();
		if ( foam.Count == 0 || _host.LoadTexture( shape ) is not { } shapeTex || _host.LoadTexture( foam[0] ) is not { } foamTex ) return null;
		var material = New( name, FlowShaderPath );
		material.Set( "g_tFoam", foamTex );
		material.Set( "g_tFoam2", (foam.Count > 1 ? _host.LoadTexture( foam[1] ) : null) ?? shapeTex );
		material.Set( "g_tShape", shapeTex );
		material.Set( "g_flShapeInRgb", shape.EndsWith( "_rgbm", StringComparison.OrdinalIgnoreCase ) ? 1f : 0f );
		return material;
	}

	// The colour map is a paint mask: green for PaintColor1, red for PaintColor2, BaseColor elsewhere, grime in alpha.
	void SetPaint( Material material, MeshSetSection section, string colorMap )
	{
		var vectors = _sources.Vectors( section );
		bool edge = colorMap?.Contains( "concreteedge", StringComparison.OrdinalIgnoreCase ) == true;
		bool striped = vectors.TryGetValue( "StripeColor", out var stripe ) || (edge && vectors.TryGetValue( "Color", out stripe ));
		if ( !striped && edge ) (striped, stripe) = (true, Vector4.One);
		material.Set( "g_vStripeColor", striped ? new Vector4( stripe.x, stripe.y, stripe.z, 1 ) : new Vector4( 1, 1, 1, 0 ) );
		bool has1 = vectors.TryGetValue( "PaintColor1", out var paint1 ) || vectors.TryGetValue( "PaintColor01", out paint1 );
		bool has2 = vectors.TryGetValue( "PaintColor2", out var paint2 ) || vectors.TryGetValue( "PaintColor02", out paint2 );
		if ( has1 && !has2 ) paint2 = paint1;
		if ( !has1 )
		{
			material.Set( "g_flPaintMask", 0f );
			return;
		}
		material.Set( "g_flPaintMask", 1f );
		var baseColor = vectors.TryGetValue( "BaseColor", out var b ) ? b : new Vector4( 0.2f );
		material.Set( "g_vBaseColor", new Vector4( baseColor.x, baseColor.y, baseColor.z, 1 ) );
		material.Set( "g_vPaintColor1", new Vector4( paint1.x, paint1.y, paint1.z, 1 ) );
		material.Set( "g_vPaintColor2", new Vector4( paint2.x, paint2.y, paint2.z, 1 ) );
	}

	internal static void SetPackedSnow( Material material, FrostbiteGameMount host, string texture ) =>
		material.Set( "g_flPackedSnow", FrostbiteTextureLoader.PackedSnow.TryGetValue( (host.Ident, texture), out var snow ) ? (float)snow : 0f );

	void SetPackedSnow( Material material, string texture ) => SetPackedSnow( material, _host, texture );

	// A window shader's mostly blue-cyan colour map is its packed masks, not the glass's colour.
	void SetPackedWindow( Material material, string texture, bool window ) =>
		material.Set( "g_flPackedWindow", window && IsBlue( texture ) ? 1f : 0f );

	bool IsBlue( string texture ) =>
		_host.LoadTexture( texture ) is not null && FrostbiteTextureLoader.Blue.TryGetValue( (_host.Ident, texture), out bool blue ) && blue;

	bool IsMask( string texture ) =>
		_host.LoadTexture( texture ) is not null && FrostbiteTextureLoader.Masks.TryGetValue( (_host.Ident, texture), out bool mask ) && mask;

	// A surface with no normal map: straight up (rg 0.5, 0.5), no packed AO or metal.
	internal static void SetFlatNormal( Material material )
	{
		material.Set( "g_tNormal", FlatNormal );
		material.Set( "g_flPackedAoMetal", 0f );
		material.Set( "g_flNormalInAlphaGreen", 0f );
	}

	static Texture _flatNormal;
	static Texture FlatNormal => _flatNormal is { IsValid: true } ? _flatNormal : _flatNormal = Texture.Create( 1, 1 ).WithData( new byte[] { 128, 128, 255, 255 } ).Finish();

	static Texture _grey;
	static Texture White => _white is { IsValid: true } ? _white : _white = Texture.Create( 1, 1 ).WithData( new byte[] { 255, 255, 255, 255 } ).Finish();
	static Texture _white;
	static Texture Grey => _grey is { IsValid: true } ? _grey : _grey = Texture.Create( 1, 1 ).WithData( new byte[] { 150, 150, 150, 255 } ).Finish();

	static string Parameter( Dictionary<string, string> variation, params string[] names )
	{
		foreach ( var name in names )
			if ( variation.TryGetValue( name, out var texture ) ) return texture;
		var suffix = names[0];
		return variation.Where( kv => kv.Key.EndsWith( suffix, StringComparison.OrdinalIgnoreCase ) && !kv.Key.StartsWith( "Negative", StringComparison.OrdinalIgnoreCase ) && !kv.Key.StartsWith( "Break", StringComparison.OrdinalIgnoreCase ) && !kv.Key.StartsWith( "Destr", StringComparison.OrdinalIgnoreCase ) && !kv.Key.Contains( "Detail", StringComparison.OrdinalIgnoreCase ) )
			.OrderBy( kv => kv.Key, StringComparer.OrdinalIgnoreCase ).Select( kv => kv.Value ).FirstOrDefault();
	}

	void SetNormal( Material material, string normal, string normalSuffix )
	{
		if ( _host.LoadTexture( normal ) is not { } normalTex ) return;
		material.Set( "g_tNormal", normalTex );

		var header = TryReadTexture( normal );
		// BC5/BC1 normal maps only carry two channels: only trust packed AO and metal on 4 channel formats.
		bool fourChannel = header?.Format is TexFormat.BC7 or TexFormat.BC3 or TexFormat.RGBA8 or TexFormat.BGRA8;
		material.Set( "g_flPackedAoMetal", normalSuffix == "nam" && fourChannel ? 1f : 0f );
		material.Set( "g_flNormalInAlphaGreen", header?.NormalInAlphaGreen == true ? 1f : 0f );
	}

	public static Material Reticle( FrostbiteGameMount host, string name, string texture )
	{
		if ( host.LoadTexture( texture ) is not { } reticle ) return null;
		var material = New( name, ReticleShaderPath );
		material.Set( "g_tReticle", reticle );
		return material;
	}

	bool UsesColorMask => GameConventions.Under( _db.Conventions.WithoutExpansion( _meshName ), _db.Conventions.ColorMaskRoots );

	internal bool IsWeapon => _db.Conventions.IsWeapon( _meshName );

	public static bool IsLens( string materialName )
	{
		var words = Words( materialName );
		return words.Contains( "glass" ) || words.Contains( "lens" );
	}

	TextureResource TryReadTexture( string textureName )
	{
		if ( !_db.Res.TryGetValue( textureName, out var res ) ) return null;
		try { return _db.ReadTexture( res ); }
		catch { return null; }
	}

	static (Role Role, string Suffix) Classify( string textureName, bool compiled = false )
	{
		textureName = StripVersion( textureName );
		int slash = textureName.LastIndexOf( '/' );
		int underscore = textureName.LastIndexOf( '_' );
		if ( underscore <= slash ) return (Role.None, "");

		var suffix = textureName[(underscore + 1)..].ToLowerInvariant();
		if ( IsShared( textureName, compiled ) ) return (Role.None, suffix);

		return RoleOf( suffix );
	}

	static (Role Role, string Suffix) RoleOf( string suffix ) =>
		suffix switch
		{
			"cs" or "c" or "ca" or "d" or "da" or "co" or "rgb" or "cm" or "cso" or "diffuse" or "col" => (Role.Color, suffix),
			"nam" or "n" or "nm" or "ns" or "nrs" or "na" or "nma" or "nao" or "noh" or "nom" or "nos" or "nss" or "nw" or "naosl" or "normal" => (Role.Normal, suffix),
			_ => (Role.None, suffix),
		};

	// What the game's conventions add to the shared reading: its own colour suffixes, and maps from the mesh's own folders
	// whose names happen to hold a shared word ("...details_01_cs").
	(Role Role, string Suffix) ClassifyOwn( string textureName, bool compiled )
	{
		var read = Classify( textureName, compiled );
		var conventions = _db.Conventions;
		if ( read.Role == Role.Color && conventions.SrgbOnlyColorSuffixes.Contains( read.Suffix ) && TryReadTexture( textureName )?.IsSrgb == false )
			return (Role.None, read.Suffix);
		if ( read.Suffix == conventions.PackedSheetSuffix && !IsShared( textureName, compiled ) )
			return (StripVersion( textureName ).Contains( "_tile_", StringComparison.OrdinalIgnoreCase ) ? Role.None : Role.Color, read.Suffix);
		if ( read.Role != Role.None ) return read;
		bool own = conventions.OwnFolderMapsOverSharedWords && !IsSharedPath( textureName, compiled ) && InMeshFolders( textureName );
		if ( !own && IsShared( textureName, compiled ) ) return read;
		if ( conventions.ColorSuffixes.Contains( read.Suffix ) ) return (Role.Color, read.Suffix);
		return own ? RoleOf( read.Suffix ) : read;
	}

	// The texture sits in a folder the mesh's path runs through, past its top three levels.
	bool InMeshFolders( string textureName )
	{
		var tex = StripVersion( textureName ).ToLowerInvariant();
		var folder = tex[..(tex.LastIndexOf( '/' ) + 1)];
		return folder.Count( c => c == '/' ) > 3 && _meshName.ToLowerInvariant().StartsWith( folder );
	}

	// The texture is among those shared by the meshes of the set this mesh is in (e.g. a sibling "_commontextures/"
	// folder under the same environment set), not detail kept for meshes elsewhere.
	bool SharedNearby( string textureName )
	{
		var tex = StripVersion( textureName ).ToLowerInvariant();
		int at = tex.IndexOf( CommonFolder, StringComparison.Ordinal );
		if ( at <= 0 ) return false;
		var set = tex[..(tex.LastIndexOf( '/', at - 1 ) + 1)];
		return set.Count( c => c == '/' ) > 2 && _meshName.ToLowerInvariant().StartsWith( set );
	}

	const string CommonFolder = "/_commontextures/";

	// Shared detail, weathering and effect textures are mixed in by the shader graph, never the base maps.
	static bool IsShared( string textureName, bool compiled )
	{
		if ( IsSharedPath( textureName, compiled ) ) return true;
		var path = StripVersion( textureName ).ToLowerInvariant();
		var file = path[(path.LastIndexOf( '/' ) + 1)..];
		foreach ( var word in SharedWords )
			if ( file.Contains( word ) ) return true;
		return false;
	}

	static bool IsSharedPath( string textureName, bool compiled )
	{
		var path = StripVersion( textureName ).ToLowerInvariant();
		return path.StartsWith( "shaders/" ) || path.Contains( "/weathering/" ) || path.Contains( "/detailmaps/" ) || path.Contains( "/detailnormalmaps/" ) || (!compiled && path.Contains( "_commontextures/" ));
	}

	bool IsSmoothnessMap( string textureName, bool compiled ) =>
		_db.Conventions.SmoothnessMapSuffix is { } wanted && Classify( textureName, compiled ).Suffix == wanted && !IsShared( textureName, compiled );

	// The smoothness channel of a packed specular map, drawn as roughness. Stored as sRGB, the GPU would have decoded it.
	void SetSmoothness( Material material, string texture )
	{
		if ( _host.LoadTexture( texture ) is not { } smoothness ) return;
		material.Set( "g_tSmoothness", smoothness );
		bool srgb = TryReadTexture( texture )?.IsSrgb == true;
		material.Set( "g_vSmoothnessMap", new Vector4( _db.Conventions.SmoothnessChannel, srgb ? 1 : 0, 0, 1 ) );
	}

	static readonly string[] SharedWords ={ "detail", "colorbreakup", "grunge", "weather", "scarring", "splash", "snowflake", "rain", "dirt_tiling", "gradient", "mask", "soot", "drip", "envmap" };

	// The game's own scores come first: a suffix can be a colour map in one game and a packed mask in another.
	int SuffixScore( string suffix ) => _db.Conventions.SuffixScores.TryGetValue( suffix, out var score ) ? score : suffix switch
	{
		"cs" or "nam" => 3,
		"c" or "d" or "nm" or "n" => 2,
		_ => 1,
	};

	// Textures that live next to the mesh and whose name mentions the section or the mesh are its own maps.
	int Score( string textureName, string suffix, string[] sectionWords )
	{
		var tex = textureName.ToLowerInvariant();
		var a = tex.Split( '/' );
		var b = _meshName.ToLowerInvariant().Split( '/' );
		int common = 0;
		for ( int i = 0; i < Math.Min( a.Length, b.Length ) - 1 && a[i] == b[i]; i++ ) common++;

		int score = common * 10 + SuffixScore( suffix );
		var file = Stem( a[^1] );
		foreach ( var w in sectionWords )
			if ( Matches( file, w ) ) score += 25;
		foreach ( var w in _meshWords )
			if ( Matches( file, w ) ) score += 8;
		return score;
	}

	// "arm" matches "arms", "citybus" matches "citybusbody".
	static bool Matches( string file, string word ) => file.Contains( word ) || (word.Length > 3 && file.Contains( word[..^1] ));

	// "t_x_cm_v2" -> "t_x_cm", "t_x_d_01" -> "t_x_d".
	static string StripVersion( string name )
	{
		int u = name.LastIndexOf( '_' );
		if ( u < 0 ) return name;
		var last = name[(u + 1)..];
		bool version = (last.Length >= 2 && (last[0] == 'v' || last[0] == 'V') && last[1..].All( char.IsDigit )) || (last.Length > 0 && last.All( char.IsDigit ));
		return version && u > name.LastIndexOf( '/' ) ? name[..u] : name;
	}

	static string Stem( string textureName )
	{
		var file = FileName( StripVersion( textureName ) ).ToLowerInvariant();
		int underscore = file.LastIndexOf( '_' );
		if ( underscore > 0 ) file = file[..underscore];
		return file.StartsWith( "t_" ) ? file[2..] : file;
	}

	static string FileName( string path ) => path[(path.LastIndexOf( '/' ) + 1)..];

	static string[] Words( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return Array.Empty<string>();
		return name.ToLowerInvariant()
			.Split( new[] { '_', ' ', '-' }, StringSplitOptions.RemoveEmptyEntries )
			.Where( w => w.Length > 2 && w is not "mat" and not "material" and not "pasted" and not "mesh" )
			.ToArray();
	}
}
