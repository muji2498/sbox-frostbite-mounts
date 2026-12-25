// frostbite_decal: a standalone module, the whole shader for Borealis.Vulkan.
// A Frostbite surface its game blends over what's behind it (a film of water, a stain, a window, a glowing plane): its
// own pixel shader, translated (frostbite_program.hlsl), gives what it's made of, how much of it there is and how much
// shows through it.

// HEADER: Description = "Frostbite decal";

#include "sbox/pass.slangh"

Mode( Forward );
#include "common/features.hlsl"

// Every material of it turns this on: the engine draws a standalone module over the sky only by its feature.
Feature( F_TRANSLUCENT, 0..1, "Translucent" );
StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );

#define BLEND_MODE_ALREADY_SET 1
#define DEPTH_STATE_ALREADY_SET 1

// the mesh's second UV set in vTextureCoords.zw
#define S_UV2 1

#include "common/shared.hlsl"

#define CUSTOM_MATERIAL_INPUTS

struct VertexInput
{
	#include "common/vertexinput.hlsl"
	float4 vColor : COLOR0 < Semantic( Color ); >;
	// each of the mesh's surfaces to itself, for its part of a lightmap
	float2 vLightmap : TEXCOORD2 < Semantic( None ); >;
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
	float4 vMeshColor : TEXCOORD13;
	// where in the level's lightmaps it's lit from, and by which place in them, -1 for none
	centroid float2 vBakedUv : TEXCOORD11;
	nointerpolation int nBakedPlace : TEXCOORD12;
};

#define FROSTBITE_LIGHTMAPPED 1
#include "frostbite/frostbite_lightmap.hlsl"

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "common/vertex.hlsl"

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput o = ProcessVertex( v );
	o.vMeshColor = v.vColor;
	o.nBakedPlace = LightmapPlaceOf( o.vVertexColor.rgb );
	o.vBakedUv = LightmapUv( o.nBakedPlace, v.vLightmap );
	o.vVertexColor.rgb = 1;
	return FinalizeVertex( o );
}

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
RenderState( BlendEnable, true );
// the light it adds, over as much of what's behind as it lets through
RenderState( SrcBlend, ONE );
RenderState( DstBlend, INV_SRC_ALPHA );
RenderState( DepthWriteEnable, false );
// drawn a little in front of the surface it lies on
RenderState( DepthBias, 250 );
RenderState( SlopeScaleDepthBias, 0.5 );

#include "common/pixel.hlsl"
#include "frostbite/frostbite_program.hlsl"
#include "frostbite/frostbite_decal.hlsl"

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	ProgramResult program = RunProgram( i.vTextureCoords, i.vPositionWithOffsetWs + g_vCameraPositionWs, i.vMeshColor, i.vNormalWs, i.vTangentUWs, i.vTangentVWs );
	// nothing to draw until its program is compiled in
	if ( !program.Ran ) discard;

	return ShadeDecal( i, program );
}

#endif // PS
