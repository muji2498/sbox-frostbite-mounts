// frostbite_model: a standalone module, the whole shader for Borealis.Vulkan (docs/reference/borealis-standalone-modules.md).
// Frostbite mesh shader (SWBF2, BF4...).
// Unpacks Frostbite's packed texture layouts:
//   g_tColor  : _cs  colour (rgb) + smoothness (a)    | _ca colour + cutout alpha | _d colour
//   g_tNormal : _nam normal (rg) + metal (b) + AO (a) | BC5/BC1 normal (rg) | BF4 NormalDXT5 normal (ag)

// HEADER: Description = "Frostbite model";

#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
Mode( ToolsShadingComplexity, "tools_shading_complexity.shader" );
#include "common/features.hlsl"

#ifndef S_ALPHA_TEST
#define S_ALPHA_TEST 1
#endif

#ifndef S_TRANSLUCENT
#define S_TRANSLUCENT 0
#endif

// the mesh's second UV set in vTextureCoords.zw
#define S_UV2 1

#include "common/shared.hlsl"

#define CUSTOM_MATERIAL_INPUTS

struct VertexInput
{
	#include "common/vertexinput.hlsl"
	// the mesh's own vertex colour; a swaying mesh's holds how much the wind moves the vertex (r) and its phase (g)
	float4 vColor : COLOR0 < Semantic( Color ); >;
	// each of the mesh's surfaces to itself, for its part of a lightmap
	float2 vLightmap : TEXCOORD2 < Semantic( None ); >;
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
	// the mesh's own vertex colour, for its material's program
	float4 vMeshColor : TEXCOORD13;
	// where in the level's lightmaps it's lit from, and by which place in them, -1 for none
	centroid float2 vBakedUv : TEXCOORD11;
	nointerpolation int nBakedPlace : TEXCOORD12;
};

#define FROSTBITE_LIGHTMAPPED 1
#include "frostbite/frostbite_lightmap.hlsl"

// a mesh's sway in the wind (its wiggle): x how much the wind moves it, y how fast it sways, z how far it bends over, w 1 when
// its vertex colours say how much each vertex moves
float4 g_vWiggle < UiGroup( ",0/,0/0" ); Default4( 0, 0, 0, 0 ); >;
// the level's wind: xy the way it blows, z its strength, w 1 when set
float4 g_vFrostbiteWind < Attribute( "FrostbiteWind" ); Default4( 0, 0, 0, 0 ); >;

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "common/vertex.hlsl"

// The level's wind as it moves a mesh: a light breeze where the level names none.
float2 SwayWind()
{
	bool windy = g_vFrostbiteWind.w > 0.5 && g_vFrostbiteWind.z > 0;
	return ( windy ? g_vFrostbiteWind.xy * g_vFrostbiteWind.z : float2( 1.6, 1.2 ) ) * g_vWiggle.x * 0.02;
}

// A wave from 0 to 1 and back, its ends eased.
float4 SwayWave( float4 x )
{
	x = abs( frac( x + 0.5 ) * 2 - 1 );
	return x * x * ( 3 - 2 * x );
}

// How far the wind moves a vertex, in inches of the world: shaken by as much as its colour says (none where it's fixed, all
// at a leaf's tip or a cloth's free edge), and bent over with its height where the mesh bends.
float3 Sway( float3 positionOs, float4 color )
{
	float2 wind = SwayWind();
	float3 position = positionOs / 39.3701;
	float phase = ( position.x + position.y + position.z + g_flTime + color.g ) * g_vWiggle.y;
	float4 waves = SwayWave( phase * float4( 0.8, 1, 4.1, 6.5 ) );
	float shake = ( waves.x + waves.y + ( waves.z + waves.w ) * length( wind ) ) * color.r * g_vWiggle.w;
	return float3( wind * ( shake + position.z * g_vWiggle.z ), 0 ) * 39.3701;
}

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput o = ProcessVertex( v );
	o.vMeshColor = v.vColor;
	o.nBakedPlace = LightmapPlaceOf( o.vVertexColor.rgb );
	o.vBakedUv = LightmapUv( o.nBakedPlace, v.vLightmap );
	o.vVertexColor.rgb = 1;
	if ( g_vWiggle.x > 0 )
	{
		o.vPositionWs += Sway( v.vPositionOs.xyz, v.vColor );
		o.vPositionPs = Position3WsToPs( o.vPositionWs );
	}
	return FinalizeVertex( o );
}

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
#include "common/pixel.hlsl"
#include "frostbite/frostbite_program.hlsl"
#include "frostbite/frostbite_model.hlsl"

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float4 color = Tex2DS( g_tColor, g_sSampler0, i.vTextureCoords.xy );
	if ( g_flAlphaTest > 0.5 )
		clip( color.a - 0.5 );
	return ShadeModel( i, color );
}

#endif // PS

