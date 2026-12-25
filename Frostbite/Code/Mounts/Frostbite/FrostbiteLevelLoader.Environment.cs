using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Levels;
using Frostbite.Resources;

namespace FrostbiteMounts;

sealed partial class FrostbiteLevelLoader
{
	void AddLighting( GameObject root, LevelEnvironment environment, FrostbiteSkyLight skyLight )
	{
		var sky = new GameObject( root, true, "Sky" );
		var skyBox = sky.AddComponent<SkyBox2D>();

		var sunObject = new GameObject( root, true, "Sun" );
		var sun = sunObject.AddComponent<DirectionalLight>();
		sun.Shadows = true;
		if ( environment is null )
		{
			sunObject.WorldRotation = Rotation.From( 50, 135, 0 );
			return;
		}

		var toSun = ToSun( environment );
		sunObject.WorldRotation = Rotation.LookAt( -toSun );
		var look = LookOf( environment, skyLight );
		sun.LightColor = look.Sun;
		sun.SkyColor = look.Ambient;

		if ( environment.PanoramicTexture is not null )
		{
			FrostbiteSkyLoader.Known[(Host.Ident, levelName, timeOfDay)] = environment;
			if ( Material.Load( $"mount://{Host.Ident}/{FrostbiteSkyLoader.NameOf( levelName, timeOfDay )}.vmat" ) is { } skyMaterial )
			{
				// The engine's image based light and the lightmapper take the sky's cube, which a panorama doesn't have.
				skyMaterial.Set( "g_tSkyTexture", SkyCube( environment, skyLight ) );
				skyBox.SkyMaterial = skyMaterial;
			}
		}

		if ( environment.FogEnabled && environment.FogEnd > environment.FogStart )
		{
			var fog = sky.AddComponent<Fog>();
			fog.FogEnabled = true;
			fog.DistanceEnabled = true;
			// Frostbite's fog ramps from none at its start to full at its end.
			fog.Mode = Sandbox.Rendering.FogMode.Distance;
			fog.DistanceRange = look.FogRange;
			fog.FalloffExponent = look.FogFalloff;
			fog.MaxDistance = look.FogRange.y;
			// The fog's colour as it is (linear): scaling it up to a full colour washes it out.
			fog.Color = look.FogColor;
			fog.MaximumOpacity = look.FogOpacity;
			// Frostbite's sky isn't fogged: its panorama carries its own haze.
			fog.SkyAffect = 0;

			// Frostbite's height fog only limits the distance fog; s&box's is a dense layer of its own, so it isn't used.
		}

		AddPostProcessing( root, environment, look );
	}

	void AddPostProcessing( GameObject root, LevelEnvironment environment, Look look )
	{
		var go = new GameObject( root, true, "Post Processing" );
		var volume = go.AddComponent<PostProcessVolume>();
		volume.SceneVolume = new Sandbox.Volumes.SceneVolume { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Infinite };

		var displayGrade = environment.HasTonemap ? DisplayGradeOf( environment ) : null;
		if ( environment.HasTonemap )
		{
			// Frostbite's exposure limits are the same multipliers s&box's auto exposure clamps to.
			var tonemap = go.AddComponent<Tonemapping>();
			tonemap.AutoExposureEnabled = true;
			// Frostbite's curves: 0 linear, 1 exponential, 2 filmic, 3 filmic neutral.
			tonemap.Mode = environment.TonemapMethod switch
			{
				0 when Conventions.UntonemappedDrawnFilmic => Tonemapping.TonemappingMode.ACES,
				0 => Tonemapping.TonemappingMode.Linear,
				1 => Tonemapping.TonemappingMode.ReinhardJodie,
				3 => Tonemapping.TonemappingMode.ACES,
				_ => Tonemapping.TonemappingMode.HableFilmic,
			};
			tonemap.CurveMaterial = displayGrade;
			tonemap.ExposureCompensation = look.Exposure;
			tonemap.MinimumExposure = look.MinExposure;
			tonemap.MaximumExposure = look.MaxExposure;
			if ( environment.BloomScale > 0 )
				go.AddComponent<Bloom>().Strength = Math.Clamp( environment.BloomScale * 2f, 0f, 2f );
		}

		// An HDR grade has the colour correction in it.
		if ( environment.HasColorCorrection && displayGrade is null )
		{
			var grade = go.AddComponent<ColorAdjustments>();
			grade.Brightness = Average( environment.Brightness );
			grade.Contrast = Average( environment.Contrast );
			grade.Saturation = Average( environment.Saturation );
			grade.HueRotate = environment.Hue;

			if ( environment.ColorGradingTexture is not null )
			{
				FrostbiteSkyLoader.Known[(Host.Ident, levelName, null)] = environment;
				if ( Texture.Load( $"mount://{Host.Ident}/{FrostbiteColorGradeLoader.NameOf( levelName )}.vtex" ) is { IsValid: true } lut )
				{
					var lookup = go.AddComponent<ColorGrading>();
					lookup.GradingMethod = ColorGrading.GradingType.LUT;
					lookup.LookupTexture = lut;
					lookup.BlendFactor = 1;
				}
			}
		}

		if ( environment.HasVignette && environment.VignetteOpacity > 0 )
		{
			var vignette = go.AddComponent<Vignette>();
			// Its colour as it is, and gentler: Frostbite's darkens the corners, s&box's at full intensity closes in on the middle.
			vignette.Color = Linear( environment.VignetteColor );
			vignette.Intensity = Math.Clamp( environment.VignetteOpacity * 0.35f, 0f, 1f );
			vignette.Smoothness = 1;
		}

		if ( environment.AmbientOcclusion )
			go.AddComponent<AmbientOcclusion>();

		AddSunFlare( go, environment );
	}

	// The level's HDR grade as a tonemap curve, for the games that have one.
	Material DisplayGradeOf( LevelEnvironment environment )
	{
		if ( !environment.MapsLightToDisplay ) return null;
		FrostbiteSkyLoader.Known[(Host.Ident, levelName, null)] = environment;
		return Material.Load( $"mount://{Host.Ident}/{FrostbiteDisplayGradeLoader.NameOf( levelName )}.vmat" ) is { IsValid: true } material ? material : null;
	}

	// SunRotationX turns around the up axis, SunRotationY lifts it above the horizon (degrees); the light shines the other way.
	internal static Vector3 ToSun( LevelEnvironment environment )
	{
		float yaw = environment.SunRotationX * MathF.PI / 180f, pitch = environment.SunRotationY * MathF.PI / 180f;
		return FrostbiteModelLoader.ConvertDirection( new Vector3( MathF.Sin( yaw ) * MathF.Cos( pitch ), MathF.Sin( pitch ), MathF.Cos( yaw ) * MathF.Cos( pitch ) ) );
	}

	// Each element's shader samples a mask, a gradient and a lookup, in that order. Elements whose textures aren't all found are left out.
	void AddSunFlare( GameObject go, LevelEnvironment environment )
	{
		if ( environment.SunFlare.Count == 0 || Host.Database is not { } db ) return;
		var flare = go.AddComponent<FrostbiteSunFlare>();
		flare.Intensity = db.Conventions.SunFlareIntensity;
		flare.SunDirection = ToSun( environment );
		var (color, intensity) = Hdr( environment.SunColor );
		flare.SunColor = color * intensity;
		foreach ( var element in environment.SunFlare )
		{
			if ( element.Shader is null ) continue;
			var textures = db.Formats.Materials.ShaderTextures( db, element.Shader ).ToList();
			var lookup = textures.FirstOrDefault( t => t.Contains( "lookup" ) );
			var others = textures.Where( t => t != lookup ).ToList();
			if ( lookup is null || others.Count < 2 ) { Log.Trace( $"{Host.Title}: sun flare {element.Shader}: textures {string.Join( ", ", textures )}" ); continue; }
			if ( Host.LoadTexture( others[0] ) is { } mask && Host.LoadTexture( others[1] ) is { } gradient && Host.LoadTexture( lookup ) is { } lookupTexture )
				flare.Elements.Add( new FrostbiteSunFlare.Element( element, mask, gradient, lookupTexture ) );
		}
		if ( flare.Elements.Count == 0 ) { flare.Destroy(); return; }
		flare.Source = LevelKey;
		FrostbiteSunFlare.Known[flare.Source] = flare.Elements.ToList();
	}

	internal readonly record struct Look( Color Sun, Color Ambient, Vector2 FogRange, float FogFalloff, Color FogColor, float FogOpacity, float Exposure, float MinExposure, float MaxExposure )
	{
		public static Look Lerp( in Look a, in Look b, float t ) => new(
			Color.Lerp( a.Sun, b.Sun, t ), Color.Lerp( a.Ambient, b.Ambient, t ), Vector2.Lerp( a.FogRange, b.FogRange, t ), a.FogFalloff.LerpTo( b.FogFalloff, t ), Color.Lerp( a.FogColor, b.FogColor, t ),
			a.FogOpacity.LerpTo( b.FogOpacity, t ), a.Exposure.LerpTo( b.Exposure, t ), a.MinExposure.LerpTo( b.MinExposure, t ), a.MaxExposure.LerpTo( b.MaxExposure, t ) );
	}

	// The level's sky as a small cube: what's seen each way or its own light by elevation where they're known, else Enlighten's sky
	// box above and below the horizon, else the outdoor light's sky and ground.
	static Texture SkyCube( LevelEnvironment environment, FrostbiteSkyLight skyLight )
	{
		var sky = environment.HasSkyBox ? environment.SkyBoxSkyColor : environment.SkyColor * 0.5f;
		var ground = environment.HasSkyBox ? environment.SkyBoxGroundColor : environment.GroundColor * 0.5f;
		var around = skyLight?.Around;
		int size = around is null ? 16 : 32;
		var data = new float[size * size * 6 * 4];
		int at = 0;
		for ( int face = 0; face < 6; face++ )
		{
			for ( int y = 0; y < size; y++ )
			{
				for ( int x = 0; x < size; x++ )
				{
					// By the cube's face order (+x, -x, +y, -y, +z, -z): its third axis is up.
					float s = (x + 0.5f) / size * 2 - 1, t = (y + 0.5f) / size * 2 - 1;
					var direction = face switch
					{
						0 => new Vector3( 1, -t, -s ),
						1 => new Vector3( -1, -t, s ),
						2 => new Vector3( s, 1, t ),
						3 => new Vector3( s, -1, -t ),
						4 => new Vector3( s, -t, 1 ),
						_ => new Vector3( -s, -t, -1 ),
					};
					float up = Math.Clamp( direction.Normal.z * 4 + 0.5f, 0, 1 );
					var above = skyLight is null ? sky : FrostbiteSkyLight.Toward( skyLight.Rows, direction.Normal );
					var below = skyLight?.Ground ?? ground;
					var color = around is null ? below + (above - below) * up : around( direction.Normal );
					data[at++] = color.x;
					data[at++] = color.y;
					data[at++] = color.z;
					data[at++] = 1;
				}
			}
		}
		var bytes = new byte[data.Length * 4];
		Buffer.BlockCopy( data, 0, bytes, 0, bytes.Length );
		return Texture.CreateCube( size, size, ImageFormat.RGBA32323232F ).WithData( bytes ).Finish();
	}

	internal static Look LookOf( LevelEnvironment environment, FrostbiteSkyLight skyLight )
	{
		float pitch = environment.SunRotationY * MathF.PI / 180f;
		var (sunColor, sunIntensity) = Hdr( environment.SunColor );

		var fogRange = new Vector2( environment.FogStart, environment.FogEnd ) * FrostbiteModelLoader.Scale;
		var (fogFalloff, fogOpacity) = FogRamp( environment );
		if ( skyLight is not null )
		{
			// Physical units say how bright the sun is against the sky, and what the camera's exposure makes of both.
			var fog = skyLight.Fog ?? environment.FogColor;
			var both = (skyLight.Sky + skyLight.Ground) * 0.5f;
			return new Look(
				sunColor * sunIntensity,
				new Color( both.x, both.y, both.z ),
				fogRange,
				fogFalloff,
				new Color( fog.x, fog.y, fog.z ),
				fogOpacity,
				environment.ExposureCompensation,
				environment.MinExposure,
				environment.MaxExposure );
		}

		Vector3 ambient;
		if ( environment.HasSkyBox )
		{
			// A disc of angular radius s covers pi s^2 of the sky: its share of the light is s^2 of a whole sky's.
			var discs = environment.SkyBoxSunLightColor * environment.SkyBoxSunLightSize * environment.SkyBoxSunLightSize
				+ environment.SkyBoxBackLightColor * environment.SkyBoxBackLightSize * environment.SkyBoxBackLightSize;
			var bounce = environment.SunColor * MathF.Max( MathF.Sin( pitch ), 0 ) * environment.GroundColor;
			ambient = (environment.SkyBoxSkyColor + environment.SkyBoxGroundColor + discs + bounce) * 0.5f;
		}
		else ambient = (environment.SkyColor + environment.GroundColor) * 0.25f;

		// s&box's filmic curve leaves out the exposure bias (x2) Frostbite's filmic has.
		float bias = environment.TonemapMethod is 0 or 1 or 3 ? 0 : 1;
		return new Look(
			sunColor * Math.Clamp( sunIntensity, 0.5f, 4f ),
			new Color( ambient.x, ambient.y, ambient.z ),
			fogRange,
			fogFalloff,
			Linear( environment.FogColor ),
			fogOpacity,
			(environment.MiddleGray > 0 ? MathF.Log2( environment.MiddleGray / 0.18f ) : 0) + bias,
			environment.MinExposure,
			MathF.Max( environment.MaxExposure, environment.MinExposure ) );
	}

	static float Average( Vector3 v ) => (v.x + v.y + v.z) / 3f;

	// The scene's fog thickens by a power of the way through it, so a curve's is the one that meets it half way.
	static (float Falloff, float Opacity) FogRamp( LevelEnvironment environment )
	{
		if ( environment.FogCurve is not { } c ) return (1, environment.FogMaxOpacity);
		float full = Math.Clamp( c.x + c.y + c.z + c.w, 0, 1 ), half = c.x / 8 + c.y / 4 + c.z / 2 + c.w;
		if ( full <= 0 ) return (1, 0);
		return (Math.Clamp( MathF.Log2( full / MathF.Max( half, 1e-3f ) ), 0.25f, 8 ), full * environment.FogMaxOpacity);
	}

	// An HDR colour as a colour (brightest channel 1) and that channel's value.
	static Color Linear( Vector3 c ) => new( Math.Clamp( c.x, 0f, 1f ), Math.Clamp( c.y, 0f, 1f ), Math.Clamp( c.z, 0f, 1f ) );

	static (Color Color, float Intensity) Hdr( Vector3 c )
	{
		float max = MathF.Max( c.x, MathF.Max( c.y, c.z ) );
		return max <= 1e-4f ? (Color.Black, 0) : (new Color( c.x / max, c.y / max, c.z / max ), max);
	}
}
