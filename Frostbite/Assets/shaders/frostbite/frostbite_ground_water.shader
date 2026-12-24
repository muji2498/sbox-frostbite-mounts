// frostbite_ground_water: a standalone module, the whole shader for Borealis.Vulkan.
// The surface of a Frostbite terrain's river or lake: its own pixel shader, translated (frostbite_program.hlsl), gives its
// colour and ripples, its mesh how deep it is, and the scene what it mirrors.

// HEADER: Description = "Frostbite river or lake";

#include "sbox/pass.slangh"

Mode( Forward );
#include "common/features.hlsl"

// Every material of it turns this on: the engine draws a standalone module over what's opaque only by its feature.
Feature( F_TRANSLUCENT, 0..1, "Translucent" );
StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );

#define BLEND_MODE_ALREADY_SET 1
#define DEPTH_STATE_ALREADY_SET 1

// how deep it is, in metres, in vTextureCoords.z
#define S_UV2 1

#include "common/shared.hlsl"

#define CUSTOM_MATERIAL_INPUTS

struct VertexInput
{
	#include "common/vertexinput.hlsl"
	// what's painted over it: how much of it there is, mostly
	float4 vMask : COLOR0 < Semantic( Color ); >;
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
	float4 vMask : TEXCOORD13;
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "common/vertex.hlsl"

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput o = ProcessVertex( v );
	o.vMask = v.vMask;
	return FinalizeVertex( o );
}

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
RenderState( BlendEnable, true );
RenderState( SrcBlend, ONE );
RenderState( DstBlend, INV_SRC_ALPHA );
RenderState( DepthWriteEnable, false );
RenderState( CullMode, NONE );

#include "common/pixel.hlsl"
#include "frostbite/frostbite_program.hlsl"
#include "frostbite/frostbite_decal.hlsl"

// how much water, in metres, hides what's behind it as well as it ever does
float g_flClear < UiGroup( ",0/,0/0" ); Default1( 1 ); Range1( 0.01, 20 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 positionWs = i.vPositionWithOffsetWs + g_vCameraPositionWs;
	ProgramResult program = RunProgram( float4( i.vTextureCoords.xy, 0, 0 ), positionWs, i.vMask, i.vNormalWs, i.vTangentUWs, i.vTangentVWs );
	// nothing to draw until its program is compiled in
	if ( !program.Ran ) discard;

	// a see-through one's ripples are over level water; they lean this surface's own way
	float3 surface = normalize( i.vNormalWs );
	if ( dot( program.Normal, program.Normal ) > 0.5 ) program.Normal = normalize( surface + program.Normal - float3( 0, 0, 1 ) );

	float down = abs( dot( normalize( g_vCameraPositionWs - positionWs ), surface ) );
	program.Opacity *= saturate( i.vTextureCoords.z / ( max( down, 0.1 ) * g_flClear ) );
	program.Through = 1 - program.Opacity;
	return ShadeDecal( i, program );
}

#endif // PS
