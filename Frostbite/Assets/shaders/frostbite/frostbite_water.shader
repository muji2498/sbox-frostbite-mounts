// frostbite_water: a standalone module, the whole shader for Borealis.Vulkan (docs/reference/borealis-standalone-modules.md).
// HEADER: Description = "s&box's water surface with Frostbite's look: shallows tinted by depth, foam on the shore and the wave crests";

#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
#include "common/features.hlsl"
Feature( F_CAUSTICS, 0..1, "Caustics" );

#define S_SPECULAR 1
#include "common/shared.hlsl"
float3 Origin < Attribute( "Origin" ); >;
float3 AxisX < Attribute( "AxisX" ); Default3( 1, 0, 0 ); >;
float3 AxisY < Attribute( "AxisY" ); Default3( 0, 1, 0 ); >;
float3 SurfaceNormal < Attribute( "SurfaceNormal" ); Default3( 0, 0, 1 ); >;
float2 HalfSize < Attribute( "HalfSize" ); Default2( 1024, 1024 ); >;
bool WaterOcean < Attribute( "WaterOcean" ); Default( 0 ); >;
float3 GridCamera < Attribute( "GridCamera" ); >;
int ClipmapLevels < Attribute( "ClipmapLevels" ); Default( 0 ); >;
int ClipmapCells < Attribute( "ClipmapCells" ); Default( 64 ); >;
float ClipmapBaseCell < Attribute( "ClipmapBaseCell" ); Default( 4 ); >;
#include "water/waves.hlsl"

// The wave mesh is a clipmap: square levels of ClipmapCells cells around the camera, each with twice
// the cell size of the one inside it. A level snaps to twice its own cell size, so its vertices stay
// fixed in the world and every other one lands on the next coarser level's grid.

float2 WaterClipmapCamera()
{
	return WaterLocal( GridCamera ).xy;
}

float WaterClipmapCell( int level )
{
	return ClipmapBaseCell * exp2( level );
}

float2 WaterClipmapCenter( float cell, float2 camera )
{
	float snap = cell * 2;
	return round( camera / snap ) * snap;
}

// How far a point has blended towards the next coarser level. Zero across most of a level, rising to one
// over its outer eighth. The coarser level's hole always starts at least ClipmapCells / 2 cells out, so
// the blend is complete wherever the two levels meet. Measured from the camera, not the snapped centres,
// so it changes smoothly as the camera moves.
float WaterClipmapMorph( float2 point, float2 camera, float cell, int level )
{
	if ( level >= ClipmapLevels - 1 )
		return 0;

	float2 distance = abs( point - camera ) / cell;
	float range = ClipmapCells / 8.0;
	return saturate( (max( distance.x, distance.y ) - (ClipmapCells * 0.5 - range)) / range );
}

// Mesh spacing that wave filtering assumes at a point, matching the vertex shader's morphed footprint.
float WaterGridFootprintAtPoint( float2 point )
{
	if ( ClipmapLevels <= 0 )
		return 0;

	float2 camera = WaterClipmapCamera();
	float2 offset = abs( point - camera );
	float reach = max( offset.x, offset.y ) / (ClipmapCells * 0.5 * ClipmapBaseCell);
	int level = clamp( (int)ceil( log2( max( reach, 0.000001 ) ) ), 0, max( ClipmapLevels - 1, 0 ) );
	float cell = WaterClipmapCell( level );
	return cell * (1 + WaterClipmapMorph( point, camera, cell, level ));
}

struct VertexInput
{
	#include "common/vertexinput.hlsl"
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
	float2 waterPoint : TEXCOORD8;
	float2 waterRest : TEXCOORD9;
	// One on the underside mesh: the same surface with its winding flipped, drawn for the faces looking down.
	nointerpolation float waterUnderside : TEXCOORD10;
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "common/vertex.hlsl"

[shader( "vertex" )] PixelInput MainVs( VertexInput i )
{
	PixelInput o = ProcessVertex( i );
	o.waterUnderside = i.vTexCoord2.y;

	if ( ClipmapLevels > 0 )
	{
		int level = (int)i.vTexCoord2.x;
		float2 camera = WaterClipmapCamera();
		float cell = WaterClipmapCell( level );
		float2 center = WaterClipmapCenter( cell, camera );
		float2 p = center + i.vTexCoord.xy * cell;

		// Near the outer edge, slide odd vertices onto their even neighbours. At the edge this level then
		// has the coarser level's vertices, and samples waves with its footprint, so the two meet without cracks.
		float morph = WaterClipmapMorph( p, camera, cell, level );
		float2 index = round( center / cell ) + i.vTexCoord.xy;
		p -= (index - 2 * floor( index * 0.5 )) * cell * morph;
		float footprint = cell * (1 + morph);

		// Fill exactly the coarser level's hole: vertices past its edge collapse onto it, leaving
		// zero-area cells. Finite water also stops at its walls.
		float2 lower = -1e30;
		float2 upper = 1e30;
		if ( level < ClipmapLevels - 1 )
		{
			float parentCell = cell * 2;
			float2 parentCenter = WaterClipmapCenter( parentCell, camera );
			float hole = (ClipmapCells / 4 + 1) * parentCell;
			lower = parentCenter - hole;
			upper = parentCenter + hole;
		}
		if ( !WaterOcean )
		{
			lower = max( lower, -HalfSize );
			upper = min( upper, HalfSize );
		}

		// A level that misses a finite body entirely collapses to one point, drawing nothing.
		p = any( lower > upper ) ? clamp( camera, -HalfSize, HalfSize ) : clamp( p, lower, upper );

		float3 offset;
		float2 slope;
		WaterWaves( p, footprint, offset, slope );
		if ( !WaterOcean )
		{
			// A finite pool samples the same wave field up to its authored walls.
			// Keep wall vertices on the wall and clip displaced interior vertices to it.
			float2 displaced = p + offset.xy;
			float2 bounded = clamp( displaced, -HalfSize, HalfSize );
			bounded = lerp( bounded, p, step( HalfSize, abs( p ) ) );
			if ( any( bounded != displaced ) )
			{
				p = WaterRestPoint( bounded, footprint, offset, slope );
				offset.xy = bounded - p;
			}
		}

		o.vPositionWs = WaterWorld( float3( p + offset.xy, offset.z ) );
		o.vPositionPs = Position3WsToPs( o.vPositionWs );
		o.vNormalWs = normalize( SurfaceNormal - AxisX * slope.x - AxisY * slope.y );
		o.waterPoint = p + offset.xy;
		o.waterRest = p;
	}
	else
	{
		// Flat water retains the two-triangle footprint.
		o.waterPoint = WaterLocal( o.vPositionWs ).xy;
		o.waterRest = o.waterPoint;
	}

	return FinalizeVertex( o );
}

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
// Use per-pixel DDGI/IBL instead of choosing one baked probe volume for the entire surface.
#define NEEDS_LIGHT_PROBE false
#define S_DIFFUSE_TWO_SIDED 1
#include "common/pixel.hlsl"
#include "water/detail.hlsl"
#include "water/overlays.hlsl"

// A WaterBody draws the surface twice, the underside with flipped winding, so each draw shows one side.
RenderState( CullMode, BACK );

bool HasRefractionTexture < Attribute( "HasRefractionTexture" ); Default( 0 ); >;
bool HasPlanarReflection < Attribute( "HasPlanarReflection" ); Default( 0 ); >;
bool ReflectionEnabled < Attribute( "ReflectionEnabled" ); Default( 1 ); >;
Texture2D RefractionTexture < Attribute( "RefractionTexture" ); SrgbRead( false ); >;
float4 RefractionViewport < Attribute( "RefractionViewport" ); Default4( 0, 0, 1, 1 ); >;
Texture2D PlanarReflectionTexture < Attribute( "PlanarReflectionTexture" ); SrgbRead( false ); >;
Texture2D PlanarReflectionDepthTexture < Attribute( "PlanarReflectionDepthTexture" ); SrgbRead( false ); >;
// Lit colour, and how much of it covers the captured scene behind: zero transmits it, one is opaque.
float3 SurfaceColor < UiType( Color ); Default3( 0.01, 0.171, 0.262 ); UiGroup( "Surface,10/10" ); >;
float Opacity < Default( 0.5 ); Range( 0, 1 ); UiGroup( "Surface,10/20" ); >;
float g_fRoughness < Default( 0 ); Range( 0, 1 ); UiGroup( "Surface,10/30" ); >;

// The same, seen from below.
float3 UndersideColor < UiType( Color ); Default3( 0.01, 0.171, 0.262 ); UiGroup( "Underside,50/10" ); >;
float UndersideOpacity < Default( 0 ); Range( 0, 1 ); UiGroup( "Underside,50/20" ); >;

// Distortion of the captured scene by the surface normals.
float RefractionStrength < Default( 1 ); Range( 0, 10 ); UiGroup( "Refraction,30/10" ); >;

// Fog seen looking down through the surface, which the WaterBody renders into its refraction capture.
// Below the surface the body's underwater fog applies instead, starting from this colour.
// Depth range: depths below the surface where the fog starts and where it's full. Depth curve: how the fog
// builds between them. Attenuation distance: with distance fog on, how far through the water removes about
// 63 percent of the light; smaller values give denser fog.
float3 WaterFogColor < UiType( Color ); Default3( 0.01, 0.171, 0.262 ); UiGroup( "Through-Surface Fog,35/10" ); >;
float2 WaterFogDepthRange < Default2( 0, 128 ); Range2( 0, 0, 4096, 4096 ); UiGroup( "Through-Surface Fog,35/20" ); >;
float WaterFogDepthCurve < Default( 0.5 ); Range( 0.1, 4 ); UiGroup( "Through-Surface Fog,35/30" ); >;
bool WaterFogDistance < Default( 0 ); UiGroup( "Through-Surface Fog,35/40" ); >;
float WaterFogAttenuationDistance < Default( 128 ); Range( 1, 4096 ); UiGroup( "Through-Surface Fog,35/50" ); >;
// Retain CPU-only parameters in compiled materials, even though no GPU instruction reads them.
Float3Attribute( WaterFogColor, WaterFogColor );
FloatAttribute( WaterFogStart, WaterFogDepthRange.x );
FloatAttribute( WaterFogEnd, WaterFogDepthRange.y );
FloatAttribute( WaterFogDepthCurve, WaterFogDepthCurve );
BoolAttribute( WaterFogDistance, WaterFogDistance );
FloatAttribute( WaterFogAttenuationDistance, WaterFogAttenuationDistance );

// Caustics the WaterBody projects onto what's below, animated with the detail normals. Only the CPU reads them;
// the texture attribute keeps the texture in the compiled material.
CreateInputTexture2D( Caustics, Linear, 8, "", "", "Caustics,40/10", Default3( 1, 1, 1 ) );
// The projector uses alpha as coverage; RGB-only packing would leave it at zero.
Texture2D g_tCaustics < Channel( RGBA, Box( Caustics ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
TextureAttribute( WaterCaustics, g_tCaustics );
float CausticsIntensity < Default( 1 ); Range( 0, 8 ); UiGroup( "Caustics,40/15" ); >;
float CausticsBrightness < Default( 1 ); Range( 0, 16 ); UiGroup( "Caustics,40/20" ); >;
float CausticsContrast < Default( 1 ); Range( 0, 8 ); UiGroup( "Caustics,40/30" ); >;
float CausticsScale < Default( 1 ); Range( 0.01, 16 ); UiGroup( "Caustics,40/35" ); >;
FloatAttribute( CausticsIntensity, CausticsIntensity );
FloatAttribute( CausticsBrightness, CausticsBrightness );
FloatAttribute( CausticsContrast, CausticsContrast );
FloatAttribute( CausticsScale, CausticsScale );

// Frostbite: the water's colour where it's shallow, fading to the surface colour by the shallow depth (inches).
float3 ShallowColor < UiType( Color ); Default3( 0.03, 0.33, 0.32 ); UiGroup( "Shallows,60/10" ); >;
float ShallowDepth < Default( 300 ); Range( 1, 4096 ); UiGroup( "Shallows,60/20" ); >;
float ShallowOpacity < Default( 0.15 ); Range( 0, 1 ); UiGroup( "Shallows,60/30" ); >;

// Foam: a band along the shore with lines of it washing in, and patches on the steepest wave crests.
float3 FoamColor < UiType( Color ); Default3( 0.85, 0.88, 0.9 ); UiGroup( "Foam,70/10" ); >;
float FoamScale < Default( 80 ); Range( 1, 1024 ); UiGroup( "Foam,70/20" ); >;
float ShoreFoamWidth < Default( 60 ); Range( 0, 1024 ); UiGroup( "Foam,70/30" ); >;
float ShoreFoamStrength < Default( 1 ); Range( 0, 2 ); UiGroup( "Foam,70/40" ); >;
float ShoreWaveSpeed < Default( 0.6 ); Range( 0, 4 ); UiGroup( "Foam,70/50" ); >;
float CrestFoamStrength < Default( 1 ); Range( 0, 2 ); UiGroup( "Foam,70/60" ); >;

// How deep the water is over the ground (inches, below zero on land), baked over a rectangle of the water's own
// plane: xy its lower corner, zw one over its size (see FrostbiteWaterShore).
bool HasShore < Attribute( "FrostbiteHasShore" ); Default( 0 ); >;
Texture2D ShoreDepthTexture < Attribute( "FrostbiteShoreDepth" ); SrgbRead( false ); >;
float4 ShoreRect < Attribute( "FrostbiteShoreRect" ); Default4( 0, 0, 1, 1 ); >;

// Bicubic (a cubic B-spline in four bilinear taps): the bake is metres a texel, and bilinear depth gives the shore's
// foam straight edges with corners at the texels
float WaterGroundDepth( float2 point )
{
	if ( !HasShore )
		return 1e6;
	float2 uv = (point - ShoreRect.xy) * ShoreRect.zw;
	if ( any( uv < 0 ) || any( uv > 1 ) )
		return 1e6;
	float2 size;
	ShoreDepthTexture.GetDimensions( size.x, size.y );
	float2 texel = uv * size - 0.5;
	float2 f = frac( texel );
	float2 base = texel - f;
	float2 f2 = f * f, f3 = f2 * f;
	float2 w0 = (1 - 3 * f + 3 * f2 - f3) / 6;
	float2 w1 = (4 - 6 * f2 + 3 * f3) / 6;
	float2 w2 = (1 + 3 * f + 3 * f2 - 3 * f3) / 6;
	float2 w3 = f3 / 6;
	float2 s0 = w0 + w1, s1 = w2 + w3;
	float2 t0 = (base - 0.5 + w1 / s0) / size;
	float2 t1 = (base + 1.5 + w3 / s1) / size;
	return (ShoreDepthTexture.SampleLevel( g_sBilinearClamp, float2( t0.x, t0.y ), 0 ).r * s0.x
		+ ShoreDepthTexture.SampleLevel( g_sBilinearClamp, float2( t1.x, t0.y ), 0 ).r * s1.x) * s0.y
		+ (ShoreDepthTexture.SampleLevel( g_sBilinearClamp, float2( t0.x, t1.y ), 0 ).r * s0.x
		+ ShoreDepthTexture.SampleLevel( g_sBilinearClamp, float2( t1.x, t1.y ), 0 ).r * s1.x) * s1.y;
}

float FoamHash( float2 cell )
{
	uint2 q = (uint2)(int2)cell;
	uint h = (q.x * 1597334677u) ^ (q.y * 3812015801u);
	h ^= h >> 16; h *= 0x7feb352du; h ^= h >> 15; h *= 0x846ca68bu; h ^= h >> 16;
	return h / 4294967295.0;
}

float FoamNoise( float2 p )
{
	float2 i = floor( p );
	float2 f = frac( p );
	f = f * f * (3 - 2 * f);
	return lerp( lerp( FoamHash( i ), FoamHash( i + float2( 1, 0 ) ), f.x ),
		lerp( FoamHash( i + float2( 0, 1 ) ), FoamHash( i + float2( 1, 1 ) ), f.x ), f.y );
}

// A drifting, broken-up pattern in 0..1: foam shows where it exceeds one less its coverage.
float FoamPattern( float2 point )
{
	float2 p = point / FoamScale;
	float t = g_flTime;
	return FoamNoise( p + float2( t * 0.07, t * 0.03 ) ) * 0.55
		+ FoamNoise( p * 2.7 + float2( -t * 0.11, t * 0.05 ) ) * 0.3
		+ FoamNoise( p * 7.3 + float2( t * 0.13, -t * 0.09 ) ) * 0.15;
}

float FoamCover( float coverage, float pattern )
{
	coverage = saturate( coverage );
	// soft-edged and never quite opaque, so it reads as foam rather than paint
	return coverage <= 0 ? 0 : smoothstep( 1 - coverage, 1 - coverage + 0.4, pattern ) * saturate( coverage * 2 ) * 0.85;
}

#include "water/lighting.hlsl"

// Exact dielectric Fresnel for the surface viewed from air.
float WaterFresnel( float cosine )
{
	float eta = 1 / 1.333;
	float sinTransmitted2 = eta * eta * (1 - cosine * cosine);
	float transmitted = sqrt( 1 - sinTransmitted2 );
	float rs = (eta * cosine - transmitted) / max( eta * cosine + transmitted, 0.0001 );
	float rp = (eta * transmitted - cosine) / max( eta * transmitted + cosine, 0.0001 );
	return saturate( (rs * rs + rp * rp) * 0.5 );
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	Material m = Material::Init( i );
	bool underwater = i.waterUnderside > 0.5;
	float3 view = WaterSurfaceToEye( m.WorldPosition );
	float2 point = i.waterPoint;
	float3 waveOffset;
	float2 gradient;
	float3 jacobian;
	WaterWaves( i.waterRest, length( fwidth( i.waterRest ) ), WATER_PIXEL_FADE, waveOffset, gradient, jacobian );
	gradient += WaterBumpSlope( point );
	float3 normal = normalize( SurfaceNormal - AxisX * gradient.x - AxisY * gradient.y );
	float2 distortion = Vector3WsToVs( normal - SurfaceNormal ).xy * float2( 0.1, -0.1 );
	m.Normal = underwater ? -normal : normal;
	m.Roughness = max( 0.001, g_fRoughness );
	float4 overlay = SampleWaterOverlays( point, normal, m.Roughness );
	if ( DepthNormals::WantsDepthNormals() )
		return DepthNormals::Output( m.Normal, m.Roughness, 1 );

	// Frostbite: shallows and foam, from the ground under this point and the waves' folding
	float ground = WaterGroundDepth( point );
	float deep = saturate( ground / ShallowDepth );
	float foam = 0;
	if ( !underwater )
	{
		float pattern = FoamPattern( point );
		// a band at the water's edge, and lines of foam running in towards it; the depth they follow wanders with
		// the pattern, so their edges ragged rather than tracing the bake's contours
		float width = max( ShoreFoamWidth, 1 );
		float wander = ground + (FoamPattern( point * 0.37 + 91.7 ) - 0.5) * width * 1.2;
		float edge = 1 - smoothstep( 0, width, wander );
		float run = frac( wander / (width * 2.5) + g_flTime * ShoreWaveSpeed * 0.25 );
		// each line: a short soft rise at its front (run near 1, towards the shore), a long fade behind it
		float lines = (run > 0.5 ? smoothstep( 0.88, 1, run ) : 1 - smoothstep( 0, 0.3, run )) * (1 - smoothstep( 0, width * 5, wander ));
		// thinning to nothing at the waterline, so the water meets the sand wet rather than in a white seam
		float wet = smoothstep( 0, width * 0.3, ground );
		foam = FoamCover( (edge + lines * 0.7) * ShoreFoamStrength, pattern ) * wet;
		// crests: where the waves squeeze the surface together hardest (a fraction of what their steepness allows),
		// whitecaps only once the waves are a decent height
		float squeeze = 1 - (jacobian.x * jacobian.z - jacobian.y * jacobian.y);
		float squeezed = squeeze / max( saturate( WaveSteepness ), 0.05 );
		float crest = saturate( (squeezed - 0.7) * 3 ) * saturate( WaveHeight / 48 );
		foam = max( foam, FoamCover( crest * CrestFoamStrength * 0.6, pattern ) );
	}

	float2 uv = CalculateViewportUv( i.vPositionSs.xy );
	float fresnel = !underwater && ReflectionEnabled ? WaterFresnel( saturate( dot( m.Normal, view ) ) ) : 0;
	fresnel *= 1 - foam;
	float reflectedCoverage = fresnel;
	float opacity = underwater ? UndersideOpacity : lerp( ShallowOpacity, Opacity, deep );
	float transmission = HasRefractionTexture ? 1 - saturate( opacity ) : 0;
	float3 refraction = 0;
	if ( HasRefractionTexture )
	{
		float2 refractUv = clamp( uv + distortion * RefractionStrength * (underwater ? 2.0 : 0.25), 0.001, 0.999 );
		refraction = RefractionTexture.SampleLevel( g_sBilinearClamp,
			RefractionViewport.xy + refractUv * RefractionViewport.zw, 0 ).rgb;
	}
	float3 surfaceColor = underwater ? UndersideColor : lerp( ShallowColor, SurfaceColor, deep );
	float3 coveredColor = surfaceColor * (1 - transmission) * (1 - overlay.a) + overlay.rgb;
	transmission *= 1 - overlay.a;
	coveredColor = lerp( coveredColor, FoamColor, foam );
	transmission *= 1 - foam;
	m.Roughness = lerp( m.Roughness, 0.7, foam );
	m.Albedo = coveredColor * (1 - reflectedCoverage);
	m.Metalness = 0;
	m.AmbientOcclusion = 1;
	float transmittedCoverage = transmission * (1 - reflectedCoverage);
	float3 transmitted = refraction * transmittedCoverage;

	Decals::Apply( m.WorldPosition, m );
	m.Roughness = max( 0.001, m.Roughness );
	CombinerInput lightingInput = ShadingModelStandard::MaterialToCombinerInput( m );
	float3 capturedReflection = 0;
	float captureWeight = 0;
	float3 reflection = 0;
	if ( !underwater && ReflectionEnabled )
	{
		// Planar water whose view rendered no reflection for its plane, because another plane covers more of
		// the screen or this one too little, uses screen-space reflections like any other water.
		if ( ReflectionMode != REFLECTION_MODE_PLANAR || !WaterHasPlanarReflection() )
		{
			float4 screen = DynamicReflections::Sample( i.vPositionSs.xy - g_vViewportOffset, sqrt( saturate( m.Roughness ) ) );
			captureWeight = saturate( screen.a );
			capturedReflection = screen.rgb * captureWeight;
		}
		else
		{
			float2 reflectUv;
			if ( WaterPlanarReflectionUv( m.WorldPosition, view, m.Normal, reflectUv ) )
			{
				float4 planar = SampleWaterPlanarReflection( reflectUv );
				captureWeight = planar.a;
				capturedReflection = planar.rgb;
			}
		}
		reflection = capturedReflection;
		if ( captureWeight < 1 )
			reflection += SampleWaterEnvironment( m, view, m.Normal, m.Roughness ) * (1 - captureWeight);
	}
	return WaterShade( m, lightingInput, reflection, capturedReflection, captureWeight, fresnel, transmitted, transmittedCoverage, underwater );
}

#endif // PS

