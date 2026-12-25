// frostbite_ground_decal: a standalone module, the whole shader for Borealis.Vulkan.
// What a Frostbite level draws over its terrain's ground (a road, the lines on it, tracks, a shore's wet edge): its own
// pixel shader, translated (frostbite_program.hlsl), blended over the ground before anything see-through is drawn.

// HEADER: Description = "Frostbite ground decal";

#include "sbox/pass.slangh"

Mode( Forward );
#include "common/features.hlsl"

#define BLEND_MODE_ALREADY_SET 1
#define DEPTH_STATE_ALREADY_SET 1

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
// the engine draws an overlay after what's opaque and before what's see-through, its meshes in their model's order
BoolAttribute( overlay, true );
BoolAttribute( DoNotCastShadows, true );

RenderState( BlendEnable, true );
RenderState( SrcBlend, ONE );
RenderState( DstBlend, INV_SRC_ALPHA );
RenderState( DepthWriteEnable, false );
// drawn a little in front of the ground it lies on
RenderState( DepthBias, 250 );
RenderState( SlopeScaleDepthBias, 0.5 );

#include "common/pixel.hlsl"
#include "frostbite/frostbite_program.hlsl"
#include "frostbite/frostbite_decal.hlsl"

// how far from the camera it's drawn, in metres; 0 at any distance
float g_flReach < UiGroup( ",0/,0/0" ); Default1( 0 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 positionWs = i.vPositionWithOffsetWs + g_vCameraPositionWs;
	// gone over the last fifth of its reach
	float shown = g_flReach > 0 ? saturate( ( 1 - distance( positionWs, g_vCameraPositionWs ) / ( g_flReach * 39.3701 ) ) * 5 ) : 1;
	if ( shown <= 0 ) discard;

	ProgramResult program = RunProgram( float4( i.vTextureCoords.xy, 0, 0 ), positionWs, i.vMask, i.vNormalWs, i.vTangentUWs, i.vTangentVWs );
	// nothing to draw until its program is compiled in
	if ( !program.Ran ) discard;
	program.Opacity *= shown;
	program.Through = lerp( 1, program.Through, shown );
	program.Emission *= shown;
	// one that gives no smoothness is as matt as the ground under it
	program.Smoothness = max( program.Smoothness, 0 );
	return ShadeDecal( i, program );
}

#endif // PS
