// frostbite_waterflow: a standalone module, the whole shader for Borealis.Vulkan (docs/reference/borealis-standalone-modules.md).
// Frostbite flowing water: packed masks scrolled down a sheet as it flows.
//   Foam, Foam2 : tiling foam, a layer a channel
//   Shape       : the sheet, mapped once over it: alpha its ragged sides, rgb the white water where it lands;
//                 or in colour alone (g_flShapeInRgb)
// Foam is drawn white over a grey-green water, and the sheet shows what's behind where the foam's thin.

// HEADER: Description = "Frostbite flowing water";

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
RenderState( CullMode, NONE );

#include "common/pixel.hlsl"

SamplerState g_sFlowWrap < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
SamplerState g_sFlowClamp < Filter( BILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;

CreateInputTexture2D( Foam, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 0.5, 0.5, 0.5, 1.0 ) );
Texture2D g_tFoam < Channel( RGBA, Box( Foam ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( Foam2, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 0.5, 0.5, 0.5, 1.0 ) );
Texture2D g_tFoam2 < Channel( RGBA, Box( Foam2 ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( Shape, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 0.5, 0.5, 0.5, 1.0 ) );
Texture2D g_tShape < Channel( RGBA, Box( Shape ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;

float3 g_vWaterColor < UiType( Color ); UiGroup( ",0/,0/0" ); Default3( 0.2, 0.27, 0.25 ); >;
float3 g_vFoamColor  < UiType( Color ); UiGroup( ",0/,0/0" ); Default3( 0.85, 0.88, 0.9 ); >;
// how fast the layers run down the sheet, in sheets a second
float g_flFlowSpeed  < UiGroup( ",0/,0/0" ); Default1( 0.5 ); Range1( 0, 4 ); >;
// a shape packed in colour, no alpha: the sheet is where any channel is
float g_flShapeInRgb < UiGroup( ",0/,0/0" ); Default1( 0 ); Range1( 0, 1 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 uv = i.vTextureCoords.xy;
	float t = g_flTime * g_flFlowSpeed;

	float3 a = Tex2DS( g_tFoam, g_sFlowWrap, uv * float2( 1, 1.5 ) - float2( 0, t ) ).rgb;
	float3 b = Tex2DS( g_tFoam2, g_sFlowWrap, uv * float2( 1.3, 2 ) - float2( 0.37, t * 1.6 ) ).rgb;
	float4 shape = Tex2DS( g_tShape, g_sFlowClamp, uv );

	float foam = saturate( max( a.g, a.b * 0.8 ) * 0.7 + a.r * 0.3 + dot( b, 1.0 / 3.0 ) * 0.45 );
	float white = saturate( foam * 0.8 + shape.r * 0.5 );

	Material m = Material::Init();
	m.Albedo           = lerp( g_vWaterColor, g_vFoamColor, white );
	float sheet = lerp( shape.a, saturate( max( shape.r, max( shape.g, shape.b ) ) * 1.5 ), g_flShapeInRgb );
	m.Opacity          = saturate( sheet * (0.45 + white * 0.6) );
	m.Roughness        = lerp( 0.08, 0.6, white );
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

