// frostbite_sky: a standalone module, the whole shader for Borealis.Vulkan (docs/reference/borealis-standalone-modules.md).
// Frostbite panoramic sky (SkyComponentData: PanoramicTexture and its UV window).
// u is the bearing (a full turn across, turned by PanoramicRotation radians); v runs from the zenith down,
// acos(up) / (pi / 2), mapped from [PanoramicUVMinY, PanoramicUVMaxY] onto the texture. Below the horizon
// the bottom row carries on. BrightnessScale lifts it into the sun's HDR range.
// Layered skies put the panorama over a sky gradient where PanoramicAlphaTexture says: a small lat-long map
// with the sun's bearing down its middle, the zenith at the top and the horizon half way down.

// HEADER: DevShader = true;
// HEADER: Description = "Frostbite panoramic sky";
// HEADER: Version = 1;

#include "sbox/pass.slangh"

Mode( Forward );

#include "vr_common_features.fxc"

#include "system.fxc"
#include "vr_common.fxc"

struct VS_INPUT
{
	float4 vPositionOs : POSITION < Semantic( PosXyz ); >;
};

struct PS_INPUT
{
	float3 vPositionWs : TEXCOORD1;

	#if ( PROGRAM == VFX_PROGRAM_VS )
		float4 vPositionPs : SV_Position;
	#endif
	#if ( PROGRAM == VFX_PROGRAM_PS )
		float4 vPositionSs : SV_Position;
	#endif
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#define IS_SPRITECARD 1
#include "system.fxc"

[shader( "vertex" )] PS_INPUT MainVs( const VS_INPUT i )
{
	PS_INPUT o;
	float flSkyboxScale = g_flNearPlane + g_flFarPlane;
	float3 vPositionWs = g_vCameraPositionWs.xyz + i.vPositionOs.xyz * flSkyboxScale;
	o.vPositionPs = Position3WsToPs( vPositionWs );
	o.vPositionWs = vPositionWs;
	return o;
}

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
#include "vr_lighting.fxc"
#include "volumetric_fog.fxc"
#include "common/classes/Fog.hlsl"

RenderState( CullMode, NONE );
RenderState( DepthWriteEnable, false );
RenderState( DepthEnable, true );
RenderState( DepthFunc, GREATER_EQUAL );

BoolAttribute( sky, true );

SamplerState g_sPanorama < Filter( BILINEAR ); AddressU( WRAP ); AddressV( CLAMP ); >;

CreateInputTexture2D( Panorama, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 0.5, 0.6, 0.7, 1.0 ) );
Texture2D g_tPanorama < Channel( RGBA, Box( Panorama ), Srgb ); OutputFormat( DXT1 ); SrgbRead( True ); >;

float4 g_vPanoramicUV < UiGroup( ",0/,0/0" ); Default4( 0.0, 1.0, 0.0, 0.5 ); >;   // min x, max x, min y, max y
float g_flPanoramicRotation < UiGroup( ",0/,0/0" ); Default1( 0.0 ); >;
float g_flPanoramicTile < UiGroup( ",0/,0/0" ); Default1( 1.0 ); >;
float g_flBrightness < UiGroup( ",0/,0/0" ); Default1( 1.0 ); Range1( 0, 64 ); >;

SamplerState g_sGradient < Filter( BILINEAR ); AddressU( WRAP ); AddressV( CLAMP ); >;
CreateInputTexture2D( PanoramaAlpha, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 1.0, 1.0, 1.0, 1.0 ) );
Texture2D g_tPanoramaAlpha < Channel( R, Box( PanoramaAlpha ), Linear ); OutputFormat( ATI1N ); SrgbRead( False ); >;
CreateInputTexture2D( Gradient, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 0.5, 0.6, 0.7, 1.0 ) );
Texture2D g_tGradient < Channel( RGBA, Box( Gradient ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( True ); >;
float g_flLayered < UiGroup( ",0/,0/0" ); Default1( 0.0 ); >;
float g_flGradientBelow < UiGroup( ",0/,0/0" ); Default1( 0.0 ); >;   // 1 where the panorama gives way to the gradient straight down
float g_flSunBearing < UiGroup( ",0/,0/0" ); Default1( 0.0 ); >;
float4 g_vSunDirection < UiGroup( ",0/,0/0" ); Default4( 0.0, 0.0, 1.0, 0.0 ); >;   // the way to the sun, and its disc's angular radius
float4 g_vSunColor < UiGroup( ",0/,0/0" ); Default4( 0.0, 0.0, 0.0, 0.0 ); >;

struct PS_OUTPUT
{
	float4 vColor0 : SV_Target0;
};

[shader( "pixel" )] PS_OUTPUT MainPs( PS_INPUT i )
{
	PS_OUTPUT o;
	float3 vRay = normalize( i.vPositionWs - g_vCameraPositionWs );

	// s&box (x forward, y left, z up) is Frostbite (z, x, y). The panorama's u turns from Frostbite's x towards its z:
	// u = 0.5 + ( atan2( z, x ) - PanoramicRotation ) / 2pi
	float bearing = atan2( vRay.x, vRay.y ) - g_flPanoramicRotation;
	float u = frac( 0.5 + bearing / ( 2.0 * 3.14159265 ) ) * g_flPanoramicTile;
	u = lerp( g_vPanoramicUV.x, g_vPanoramicUV.y, u );

	float down = acos( clamp( vRay.z, -1.0, 1.0 ) ) / ( 0.5 * 3.14159265 );
	// The window's rows are elevations: 1 straight up, 0 the horizon, -1 straight down, the panorama's top row at the highest.
	float v = saturate( ( g_vPanoramicUV.w - ( 1.0 - down ) ) / max( g_vPanoramicUV.w - g_vPanoramicUV.z, 1e-4 ) );

	float3 vColor = g_tPanorama.SampleLevel( g_sPanorama, float2( u, v ), 0 ).rgb;
	// The last twentieth of the way down, where the panorama's rows close on a point.
	float below = g_flGradientBelow * saturate( down * 10.0 - 19.0 );
	if ( g_flLayered > 0.5 || below > 0.0 )
	{
		float alpha = g_flLayered > 0.5 ? g_tPanoramaAlpha.SampleLevel( g_sPanorama, float2( u, v ), 0 ).r : 1.0;
		alpha *= 1.0 - below;
		float2 vGradientUv = float2( frac( 0.5 + ( atan2( vRay.y, vRay.x ) - g_flSunBearing ) / ( 2.0 * 3.14159265 ) ), down * 0.5 );
		float3 vGradient = g_tGradient.SampleLevel( g_sGradient, vGradientUv, 0 ).rgb;
		vColor = lerp( vGradient, vColor, alpha );
	}
	vColor *= g_flBrightness;

	// the sun's disc (SunSize, SunScale), its edge softened over the outer sixth
	if ( g_vSunDirection.w > 0 )
	{
		float angle = acos( clamp( dot( vRay, normalize( g_vSunDirection.xyz ) ), -1.0, 1.0 ) );
		vColor += g_vSunColor.rgb * ( 1.0 - smoothstep( g_vSunDirection.w * 0.83, g_vSunDirection.w, angle ) );
	}

	o.vColor0 = float4( vColor, 1.0 );
	o.vColor0.rgb = Fog::ApplySky( i.vPositionWs, i.vPositionSs.xy, vColor );
	return o;
}

#endif // PS

