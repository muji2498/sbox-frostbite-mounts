// frostbite_lightning: a standalone module, the whole shader for Borealis.Vulkan (docs/reference/borealis-standalone-modules.md).
// Frostbite lightning bolt, added over the frame, driven by three shader values its strike's sequence animates:
//   Brightness    : x, the bolt's flash
//   LightningGlow : rgb, the bolt's colour while it's lit
//   EmberColor    : rgb, the colour the channel glows as it cools
// Its mask holds a layer a channel: blue the channel itself, red the glow around it, green sparks.
// All zero it adds nothing.

// HEADER: Description = "Frostbite lightning bolt";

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
RenderState( DstBlend, ONE );
RenderState( DepthWriteEnable, false );
RenderState( CullMode, NONE );

#include "common/pixel.hlsl"

SamplerState g_sMask < Filter( BILINEAR ); AddressU( WRAP ); AddressV( WRAP ); >;
Texture2D LightningMask < Attribute( "LightningMask" ); SrgbRead( false ); >;

float4 Brightness < Attribute( "Brightness" ); Default4( 0, 0, 0, 0 ); >;
float4 LightningGlow < Attribute( "LightningGlow" ); Default4( 0, 0, 0, 0 ); >;
float4 EmberColor < Attribute( "EmberColor" ); Default4( 0, 0, 0, 0 ); >;
// Frostbite's values are in its own exposure: these bring them to the frame's
float FlashScale < Attribute( "LightningFlashScale" ); Default( 0.06 ); >;
float EmberScale < Attribute( "LightningEmberScale" ); Default( 0.5 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float3 mask = LightningMask.Sample( g_sMask, i.vTextureCoords.xy ).rgb;
	float flash = max( Brightness.x, 0 ) * FlashScale;
	float3 channel = mask.b * float3( 0.85, 0.9, 1.0 ) * flash;
	float3 glow = mask.r * mask.r * max( LightningGlow.rgb, 0 ) * flash * 0.35;
	float3 sparks = mask.g * max( EmberColor.rgb, 0 ) * EmberScale;
	return float4( channel + glow + sparks, 1 );
}

#endif // PS

