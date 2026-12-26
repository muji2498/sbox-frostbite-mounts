using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Levels;

// Inside the namespace so these win over s&box's global vector types.

/// <summary>
/// A level's visual environments. Every light in one is in the same scale, about 1 for a lit white surface, whether its files
/// give them relative to each other or in physical units.
/// </summary>
public sealed partial class LevelEnvironment
{
	public List<string> Sources { get; } = new();

	// SunRotationX turns around the up axis, SunRotationY lifts the sun above the horizon.
	public bool HasOutdoorLight { get; private set; }
	public float SunRotationX { get; private set; }
	public float SunRotationY { get; private set; } = 45;
	public Vector3 SunColor => _sunColor * SunToScene;
	public Vector3 SkyColor { get; private set; } = new( 0.3f );
	public Vector3 GroundColor { get; private set; } = new( 0.1f );

	// EnlightenComponentData's sky box: the ambient the baked lighting was lit with.
	public bool HasSkyBox { get; private set; }
	public Vector3 SkyBoxSkyColor => _skyBoxSkyColor * LuminanceToScene;
	public Vector3 SkyBoxGroundColor => _skyBoxGroundColor * LuminanceToScene;
	// The sky box's sun and back light: each a colour and an angular radius (radians).
	public Vector3 SkyBoxSunLightColor => _skyBoxSunLightColor * LuminanceToScene;
	public float SkyBoxSunLightSize { get; private set; }
	public Vector3 SkyBoxBackLightColor => _skyBoxBackLightColor * LuminanceToScene;
	public float SkyBoxBackLightSize { get; private set; }
	// The share of light the ground sends back (TerrainColor).
	public Vector3 GroundAlbedo { get; private set; } = new( 0.1f );
	public bool FogEnabled { get; private set; }
	public float FogStart { get; private set; }
	public float FogEnd { get; private set; }
	public Vector3 FogColor => _fogColor * LuminanceToScene;
	// Fog coloured by the sky gradient's horizon, not by FogColor.
	public bool FogFromGradient { get; private set; }
	// The most the fog hides (TransparencyFadeClamp).
	public float FogMaxOpacity { get; private set; } = 1;
	// How the fog thickens from its start to its end: a cubic's terms, the highest power's first (Curve). Null thickens evenly.
	public Vector4? FogCurve { get; private set; }
	public bool HeightFogEnabled { get; private set; }
	public float HeightFogAltitude { get; private set; }
	public float HeightFogDepth { get; private set; }

	// SkyComponentData: the panorama, its UV window (min x, max x, min y, max y), turn (radians) and brightness.
	public string PanoramicTexture { get; private set; }
	// The panorama's coverage: where it's clear, the gradient shows through.
	public string PanoramicAlphaTexture { get; private set; }
	// The sky behind the panorama: a small lat-long map, the sun's bearing across the middle, zenith at the top.
	public string SkyGradientTexture { get; private set; }
	public Vector4 PanoramicUV { get; private set; } = new( 0, 1, 0, 1 );
	public float PanoramicRotation { get; private set; }
	public float PanoramicTile { get; private set; } = 1;
	public float SkyBrightness => _skyLuminance * LuminanceToScene;
	// Whether the panorama is a lat-long picture of all there is to see (HdriTexture), below the horizon too. Its sky gradient is
	// then the same picture blurred and turned as it is, which the fog has its colours from whichever way one looks.
	public bool SkyIsWhole { get; private set; }
	// The sun disc's angular radius (radians); 0 for none.
	public float SunSize { get; private set; }
	public Vector3 SunDiscColor => _sunColor * _sunScale * LuminanceToScene;
	public IReadOnlyList<SunFlareElement> SunFlare { get; private set; } = Array.Empty<SunFlareElement>();

	// TonemapComponentData: exposure limits (multipliers of the scene's light) and bloom.
	public bool HasTonemap { get; private set; }
	public float MiddleGray { get; private set; } = 0.18f;
	public float MinExposure => _exposureValues is { } ev ? ExposureAt( ev.Max - ExposureCompensation ) : _minExposure;
	public float MaxExposure => _exposureValues is { } ev ? ExposureAt( ev.Min - ExposureCompensation ) : _maxExposure;
	// Stops over the metered exposure. An exposure value is held to its range before they're added, so they move the range too.
	public float ExposureCompensation { get; private set; }
	public float BloomScale { get; private set; }
	// The tonemapping curve: 0 linear, 1 exponential, 2 filmic, 3 filmic neutral.
	public int TonemapMethod { get; private set; } = 2;

	public bool HasColorCorrection { get; private set; }
	public Vector3 Brightness { get; private set; } = Vector3.One;
	public Vector3 Contrast { get; private set; } = Vector3.One;
	public Vector3 Saturation { get; private set; } = Vector3.One;
	public float Hue { get; private set; }
	// The colour grading cube: a 32 x 32 x 32 volume texture, red across, green down, blue through.
	public string ColorGradingTexture { get; private set; }
	// The cube that grades light before it's mapped to the display (see DisplayGrade), in place of a tonemap curve and the cube above.
	public string HdrColorGradingTexture { get; private set; }
	// Whether light is mapped to the display that way, graded or not: a level of an engine with HDR grades that has no cube of the other kind alone.
	// So is one whose engine's film curve is known, which comes before the cube above.
	public bool MapsLightToDisplay => FilmsLight || _hasHdrGrade && (HdrColorGradingTexture is not null || ColorGradingTexture is null);
	public bool FilmsLight { get; private set; }
	bool _hasHdrGrade;

	// Whether it grades light the same as another does.
	public bool GradesAs( LevelEnvironment other ) => HdrColorGradingTexture == other.HdrColorGradingTexture && HasColorCorrection == other.HasColorCorrection
		&& Brightness == other.Brightness && Contrast == other.Contrast && Saturation == other.Saturation
		&& FilmsLight == other.FilmsLight && (!FilmsLight || TonemapMethod == other.TonemapMethod && ColorGradingTexture == other.ColorGradingTexture);

	// FilmGrainComponentData's colour scale, 0 when off.
	public float FilmGrain { get; private set; }

	public bool HasVignette { get; private set; }
	public Vector3 VignetteColor { get; private set; }
	public float VignetteOpacity { get; private set; }
	public float VignetteExponent { get; private set; } = 1;
	public bool AmbientOcclusion { get; private set; }

	// WindComponentData: the bearing the wind blows towards (degrees) and its strength.
	public float WindDirection { get; private set; }
	public float WindStrength { get; private set; }
	public string ScreenEffect { get; private set; }

	// SkyType's lat-long picture; the others are the panorama and its layers.
	const int WholeSky = 1;

	internal static LevelEnvironment Blend( AssetDatabase db, IEnumerable<EbxPartition> blueprints )
	{
		var visible = new List<(EbxPartition Blueprint, int Priority, int Components)>();
		foreach ( var blueprint in blueprints )
		{
			var entity = blueprint.Objects.FirstOrDefault( o => o.Type == "VisualEnvironmentEntityData" );
			if ( entity is null || !entity.Get( "Enabled", true ) || Convert.ToSingle( entity["Visibility"] ?? 1f ) <= 0 ) continue;
			visible.Add( (blueprint, Convert.ToInt32( entity["Priority"] ?? 0 ), blueprint.Objects.Count( o => o.Type.EndsWith( "ComponentData" ) )) );
		}
		if ( visible.Count == 0 ) return null;

		var basis = visible.OrderByDescending( v => v.Components ).ThenBy( v => v.Priority ).First();
		var environment = new LevelEnvironment();
		environment.Apply( db, basis.Blueprint );
		foreach ( var overlay in visible.Where( v => v.Priority > basis.Priority ).OrderBy( v => v.Priority ) )
			environment.Apply( db, overlay.Blueprint );
		environment.SetReference();
		return environment.HasOutdoorLight ? environment : null;
	}

	// The environment with the most to it, for a level whose every environment is switched.
	internal static List<EbxPartition> Fullest( IEnumerable<EbxPartition> blueprints ) =>
		blueprints.Where( b => b.Objects.Any( o => o.Type == "OutdoorLightComponentData" && o.Get( "Enable", true ) ) )
			.OrderByDescending( b => b.Objects.Count( o => o.Type.EndsWith( "ComponentData" ) ) ).Take( 1 ).ToList();

	internal static LevelEnvironment With( AssetDatabase db, IEnumerable<EbxPartition> steady, EbxPartition overlay )
	{
		var environment = Blend( db, steady );
		if ( environment is null ) return null;
		environment.Apply( db, overlay );
		environment.Overlaid = overlay.Objects.Where( o => o.Type.EndsWith( "ComponentData" ) && Relights( o ) ).Select( o => o.Type ).ToHashSet();
		return environment;
	}

	// An outdoor light can be laid over another for its particles' shadows alone, which leaves the light as it is.
	static bool Relights( EbxObject component ) => component.Type != "OutdoorLightComponentData"
		|| component["PropertyOverrides"] is not List<object> overrides || overrides.OfType<string>().Any( f => f is "Enable" or "SunColor" or "SunIntensity" or "SkyColor" or "GroundColor" );

	// The components the overlaid environment has: what a fade to it changes. Empty for the level's own.
	public IReadOnlySet<string> Overlaid { get; private set; } = new HashSet<string>();

	// Each component as the environments so far leave it.
	readonly Dictionary<string, EbxObject> _laid = new();

	// A component over the one before it: only the fields it overrides, where its engine lists them, else all of it.
	EbxObject Lay( EbxObject component )
	{
		if ( !component.Type.EndsWith( "ComponentData" ) ) return component;
		if ( component["PropertyOverrides"] is not List<object> overrides || !_laid.TryGetValue( component.Type, out var under ) ) return _laid[component.Type] = component;
		var over = new EbxObject { Type = component.Type };
		foreach ( var (field, value) in under.Fields ) over.Fields[field] = value;
		foreach ( var field in overrides.OfType<string>() )
			if ( component.Fields.TryGetValue( field, out var value ) ) over.Fields[field] = value;
		return _laid[component.Type] = over;
	}

	void Apply( AssetDatabase db, EbxPartition blueprint )
	{
		Sources.Add( blueprint.Root?["Name"] as string );
		foreach ( var component in blueprint.Objects )
		{
			var c = Lay( component );
			switch ( c.Type )
			{
				case "OutdoorLightComponentData" when c.Get( "Enable", true ):
					HasOutdoorLight = true;
					SunRotationX = c.Get( "SunRotationX", 0f );
					SunRotationY = c.Get( "SunRotationY", 45f );
					_sunColor = Vec3( c, "SunColor" );
					_sunIlluminance = c["SunIntensity"] as float?;
					SkyColor = Vec3( c, "SkyColor" );
					GroundColor = Vec3( c, "GroundColor" );
					break;

				// Laid over the level's to put its sun out.
				case "OutdoorLightComponentData" when HasOutdoorLight && !ReferenceEquals( c, component ):
					_sunColor = Vector3.Zero;
					break;

				case "EnlightenComponentData":
					GroundAlbedo = Vec3( c, "TerrainColor", GroundAlbedo );
					if ( !c.Get( "SkyBoxEnable", false ) ) break;
					HasSkyBox = true;
					_skyBoxSkyColor = Vec3( c, "SkyBoxSkyColor" );
					_skyBoxGroundColor = Vec3( c, "SkyBoxGroundColor" );
					_skyBoxSunLightColor = Vec3( c, "SkyBoxSunLightColor" );
					SkyBoxSunLightSize = c.Get( "SkyBoxSunLightColorSize", 0f );
					_skyBoxBackLightColor = Vec3( c, "SkyBoxBackLightColor" );
					SkyBoxBackLightSize = c.Get( "SkyBoxBackLightColorSize", 0f );
					break;

				case "FogComponentData":
					FogEnabled = c.Get( "Enable", false );
					FogStart = c.Get( "Start", 0f );
					FogEnd = c.Get( "End", 0f );
					_fogColor = Vec3( c, "FogColor" );
					FogFromGradient = c.Get( "FogGradientEnable", false );
					if ( db.Conventions.FogFollowsCurve && c.GetObject( "Curve" ) is not null ) FogCurve = Vec4( c, "Curve" );
					FogMaxOpacity = c.Fields.ContainsKey( "TransparencyFadeClamp" ) ? Math.Clamp( c.Get( "TransparencyFadeClamp", 1f ), 0f, 1f ) : 1;
					if ( FogMaxOpacity <= 0 ) FogMaxOpacity = 1;
					HeightFogEnabled = c.Get( "HeightFogEnable", false );
					HeightFogAltitude = c.Get( "HeightFogAltitude", 0f );
					HeightFogDepth = c.Get( "HeightFogDepth", 0f );
					break;

				case "SkyComponentData" when c.Get( "Enable", true ):
					if ( c["PanoramicTexture"] is EbxPointer { External: { } texture } )
					{
						PanoramicTexture = db.ResolveFileGuid( texture.FileGuid, "" );
						PanoramicUV = new Vector4( c.Get( "PanoramicUVMinX", 0f ), c.Get( "PanoramicUVMaxX", 1f ), c.Get( "PanoramicUVMinY", 0f ), c.Get( "PanoramicUVMaxY", 1f ) );
						PanoramicRotation = c.Get( "PanoramicRotation", 0f );
						PanoramicTile = c.Get( "PanoramicTileFactor", 1f );
						PanoramicAlphaTexture = c["PanoramicAlphaTexture"] is EbxPointer { External: { } alpha } ? db.ResolveFileGuid( alpha.FileGuid, "" ) : null;
						SkyIsWhole = false;
					}
					if ( Convert.ToInt32( c["SkyType"] ?? 0 ) == WholeSky && c["HdriTexture"] is EbxPointer { External: { } whole } )
					{
						PanoramicTexture = db.ResolveFileGuid( whole.FileGuid, "" );
						PanoramicUV = new Vector4( 0, 1, -1, 1 );
						// In degrees, and as the sun's bearing is: from z towards x.
						PanoramicRotation = (90 - c.Get( "HdriRotation", 0f )) * MathF.PI / 180;
						PanoramicTile = 1;
						PanoramicAlphaTexture = null;
						SkyIsWhole = true;
					}
					SkyGradientTexture = c["SkyGradientTexture"] is EbxPointer { External: { } gradient } ? db.ResolveFileGuid( gradient.FileGuid, "" ) : null;
					_skyLuminance = c["LuminanceScale"] as float? ?? c.Get( "BrightnessScale", 1f );
					SunSize = c.Get( "SunSize", 0f );
					_sunScale = c.Get( "SunScale", 0f );
					break;

				case "SunFlareComponentData" when c.Get( "Enable", true ):
					SunFlare = ReadSunFlare( db, c );
					break;

				case "TonemapComponentData":
					HasTonemap = true;
					MiddleGray = c.Get( "MiddleGray", 0.18f );
					_minExposure = c.Get( "MinExposure", 0f );
					_maxExposure = c.Get( "MaxExposure", 0f );
					ExposureCompensation = c.Get( "ExposureCompensation", 0f );
					_exposureValues = !c.Get( "AutomaticExposure", true ) && c["EV"] is float fixedEv ? (fixedEv, fixedEv)
						: c["MinEV"] is float minEv && c["MaxEV"] is float maxEv ? (minEv, MathF.Max( minEv, maxEv )) : null;
					BloomScale = Vec3( c, "BloomScale" ).x;
					TonemapMethod = Convert.ToInt32( c["TonemapMethod"] ?? 2 );
					FilmsLight = db.Conventions.BakesFilmCurve;
					break;

				case "FilmGrainComponentData":
					FilmGrain = c.Get( "Enable", false ) ? Vec3( c, "ColorScale" ).x : 0;
					break;

				case "ColorCorrectionComponentData":
					HasColorCorrection = c.Get( "Enable", true );
					Brightness = Vec3( c, "Brightness", Vector3.One );
					Contrast = Vec3( c, "Contrast", Vector3.One );
					Saturation = Vec3( c, "Saturation", Vector3.One );
					Hue = c.Get( "Hue", 0f );
					_hasHdrGrade |= c.Fields.ContainsKey( "HdrColorGradingLut" );
					if ( c.Get( "ColorGradingEnable", false ) )
					{
						if ( c["ColorGradingTexture"] is EbxPointer { External: { } cube } ) ColorGradingTexture = db.ResolveFileGuid( cube.FileGuid, "" );
						if ( c["HdrColorGradingLut"] is EbxPointer { External: { } hdrCube } ) HdrColorGradingTexture = db.ResolveFileGuid( hdrCube.FileGuid, "" );
					}
					break;

				case "VignetteComponentData":
					HasVignette = c.Get( "Enable", false );
					VignetteColor = Vec3( c, "Color" );
					VignetteOpacity = c.Get( "Opacity", 0f );
					VignetteExponent = c.Get( "Exponent", 1f );
					break;

				case "DynamicAOComponentData":
					AmbientOcclusion = c.Get( "Enable", false );
					break;

				case "ScreenEffectComponentData" when c["Shader"] is EbxPointer { External: { } shader }:
					ScreenEffect = db.ResolveFileGuid( shader.FileGuid, "" )?.ToLowerInvariant();
					break;

				case "WindComponentData":
					WindDirection = c.Get( "WindDirection", 0f );
					WindStrength = c.Get( "WindStrength", 0f );
					break;
			}
		}
	}

	static List<SunFlareElement> ReadSunFlare( AssetDatabase db, EbxObject c )
	{
		var elements = new List<SunFlareElement>();
		for ( int i = 1; c[$"Element{i}Enable"] is not null; i++ )
		{
			var e = $"Element{i}";
			if ( !c.Get( e + "Enable", false ) || c[e + "Shader"] is not EbxPointer { External: { } shader } ) continue;
			var size = c.GetObject( e + "Size" );
			elements.Add( new SunFlareElement
			{
				Shader = db.ResolveFileGuid( shader.FileGuid, "" )?.ToLowerInvariant(),
				RayDistance = c.Get( e + "RayDistance", 0f ),
				Size = new Vector2( size?.Get( "x", 1f ) ?? 1, size?.Get( "y", 1f ) ?? 1 ),
				Rotation = c.Get( e + "RotationLocal", 0f ),
				RotationDistMultiplier = c.Get( e + "RotationDistMultiplier", 0f ),
				AlignedToRay = c.Get( e + "RotationAlignedToRay", false ),
				SizeOccluderCurve = Vec4( c, e + "SizeOccluderCurve" ),
				SizeScreenPosCurve = Vec4( c, e + "SizeScreenPosCurve" ),
				AlphaOccluderCurve = Vec4( c, e + "AlphaOccluderCurve" ),
				AlphaScreenPosCurve = Vec4( c, e + "AlphaScreenPosCurve" ),
				RotationDistCurve = Vec4( c, e + "RotationDistCurve" ),
			} );
		}
		return elements;
	}

	static Vector3 Vec3( EbxObject c, string field, Vector3 fallback = default ) =>
		c.GetObject( field ) is { } v ? new Vector3( v.Get( "x", 0f ), v.Get( "y", 0f ), v.Get( "z", 0f ) ) : fallback;

	static Vector4 Vec4( EbxObject c, string field ) =>
		c.GetObject( field ) is { } v ? new Vector4( v.Get( "x", 0f ), v.Get( "y", 0f ), v.Get( "z", 0f ), v.Get( "w", 0f ) ) : default;

	public override string ToString() => $"{string.Join( " + ", Sources )}: sun {SunColor} at {SunRotationX}/{SunRotationY}, sky {PanoramicTexture ?? "none"}";
}
