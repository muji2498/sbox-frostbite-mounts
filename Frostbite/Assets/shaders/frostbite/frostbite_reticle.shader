// frostbite_reticle: a standalone module, the whole shader for Borealis.Vulkan (docs/reference/borealis-standalone-modules.md).
// Frostbite sight reticle: the texture's alpha, glowing in the reticle colour, premultiplied so it stays
// visible against a bright sky. Only drawn while the view model sets FrostbiteReticle to 1.

// HEADER: Description = "Frostbite reticle";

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
RenderState( SrcBlend, ONE );
RenderState( DstBlend, INV_SRC_ALPHA );
RenderState( DepthWriteEnable, false );
RenderState( CullMode, NONE );

#include "common/pixel.hlsl"

SamplerState g_sReticle < Filter( ANISO ); AddressU( CLAMP ); AddressV( CLAMP ); >;

CreateInputTexture2D( Reticle, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 0.0, 0.0, 0.0, 0.0 ) );
Texture2D g_tReticle < Channel( RGBA, Box( Reticle ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;

float3 g_vReticleColor < UiType( Color ); UiGroup( ",0/,0/0" ); Default3( 1.0, 0.08, 0.04 ); >;
float g_flReticleBrightness < UiGroup( ",0/,0/0" ); Default1( 2.0 ); Range1( 0, 32 ); >;

// set on the view model's scene object while aimed in
float g_flReticleVisible < Attribute( "FrostbiteReticle" ); Default1( 0.0 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float mask = Tex2DS( g_tReticle, g_sReticle, i.vTextureCoords.xy ).a * g_flReticleVisible;
	return float4( g_vReticleColor * g_flReticleBrightness * mask, mask );
}

#endif // PS

