// frostbite_multiply: a standalone module, the whole shader for Borealis.Vulkan (docs/reference/borealis-standalone-modules.md).
// Frostbite shadow plane: a dark blob on white, multiplied over what's below with no depth written.

// HEADER: Description = "Frostbite multiply";

#include "sbox/pass.slangh"

Mode( Forward );
#include "common/features.hlsl"

#define S_TRANSLUCENT 1
#define BLEND_MODE_ALREADY_SET 1
#define DEPTH_STATE_ALREADY_SET 1

#include "common/shared.hlsl"

#define CUSTOM_MATERIAL_INPUTS

struct VertexInput
{
	#include "common/vertexinput.hlsl"
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "common/vertex.hlsl"

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	return FinalizeVertex( ProcessVertex( v ) );
}

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
RenderState( BlendEnable, true );
RenderState( SrcBlend, DEST_COLOR );
RenderState( DstBlend, ZERO );
RenderState( DepthWriteEnable, false );
RenderState( CullMode, NONE );

#include "common/pixel.hlsl"

SamplerState g_sShadow < Filter( ANISO ); AddressU( CLAMP ); AddressV( CLAMP ); >;

CreateInputTexture2D( Shadow, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1.0, 1.0, 1.0, 1.0 ) );
Texture2D g_tShadow < Channel( RGBA, Box( Shadow ), Srgb ); OutputFormat( DXT5 ); SrgbRead( True ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	return float4( Tex2DS( g_tShadow, g_sShadow, i.vTextureCoords.xy ).rgb, 1 );
}

#endif // PS

