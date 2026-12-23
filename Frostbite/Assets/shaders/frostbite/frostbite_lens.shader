// frostbite_lens: a standalone module, the whole shader for Borealis.Vulkan (docs/reference/borealis-standalone-modules.md).
// Frostbite weapon lens (scope and sight glass), over the shared lens mask:
//   b : the clear aperture - 1 in the middle, falling off towards the rim
//   r : smudges and scratches, heaviest at the rim
// The glass is a thin dark tint, darkening and dulling to the rim and where it's dirty.

// HEADER: Description = "Frostbite lens";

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
RenderState( SrcBlend, SRC_ALPHA );
RenderState( DstBlend, INV_SRC_ALPHA );
RenderState( DepthWriteEnable, false );

#include "common/pixel.hlsl"

SamplerState g_sLens < Filter( ANISO ); AddressU( CLAMP ); AddressV( CLAMP ); >;

CreateInputTexture2D( Lens, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 0.0, 1.0, 1.0, 1.0 ) );
Texture2D g_tLens < Channel( RGBA, Box( Lens ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;

float3 g_vLensTint      < UiType( Color ); UiGroup( ",0/,0/0" ); Default3( 0.02, 0.03, 0.035 ); >;
float g_flClearOpacity  < UiGroup( ",0/,0/0" ); Default1( 0.1 ); Range1( 0, 1 ); >;
float g_flRimOpacity    < UiGroup( ",0/,0/0" ); Default1( 0.85 ); Range1( 0, 1 ); >;
float g_flDirtOpacity   < UiGroup( ",0/,0/0" ); Default1( 0.35 ); Range1( 0, 1 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 uv = i.vTextureCoords.xy;
	float4 lens = Tex2DS( g_tLens, g_sLens, uv );

	float clear = saturate( lens.b );
	float dirt = saturate( lens.r );

	Material m = Material::Init();
	m.Albedo           = g_vLensTint;
	m.Opacity          = saturate( lerp( g_flRimOpacity, g_flClearOpacity, clear ) + dirt * g_flDirtOpacity );
	m.Roughness        = lerp( 0.04, 0.5, dirt );
	m.Metalness        = 0;
	m.AmbientOcclusion = 1;
	m.TintMask         = 1;
	m.Transmission     = 0;
	m.Emission         = float3( 0, 0, 0 );

	m.Normal        = normalize( i.vNormalWs );
	m.WorldTangentU = i.vTangentUWs;
	m.WorldTangentV = i.vTangentVWs;
	m.TextureCoords = uv;

	return ShadingModelStandard::Shade( i, m );
}

#endif // PS

