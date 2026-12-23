// frostbite_grade: a standalone module, the whole shader for Borealis.Vulkan (docs/reference/borealis-standalone-modules.md).
// The tonemap curve of a level lit in physical units (Tonemapping.CurveMaterial): the exposed HDR frame through the lookup
// DisplayGrade bakes from the game's HDR grading cube. The lookup is indexed by ST 2084 codes, linear 1 being 100 nits, and holds
// sRGB codes: a cube of 33 laid out flat, red along each slice, green down it, the slices side by side in blue.

// HEADER: Description = "Frostbite HDR grade and display mapping";
// HEADER: DevShader = true;

#include "sbox/pass.slangh"

Mode( Default );
Mode( VrForward );

#include "postprocess/shared.hlsl"

struct VertexInput
{
	float3 vPositionOs : POSITION < Semantic( PosXyz ); >;
	float2 vTexCoord : TEXCOORD0 < Semantic( LowPrecisionUv ); >;
};

struct PixelInput
{
	float2 vTexCoord : TEXCOORD0;

	#if ( PROGRAM == VFX_PROGRAM_VS )
		float4 vPositionPs : SV_Position;
	#endif

	#if ( ( PROGRAM == VFX_PROGRAM_PS ) )
		float4 vPositionSs : SV_Position;
	#endif
};

#if ( PROGRAM == VFX_PROGRAM_VS )
[shader( "vertex" )] PixelInput MainVs( VertexInput i )
{
	PixelInput o;
	o.vPositionPs = float4( i.vPositionOs.xyz, 1.0f );
	o.vTexCoord = i.vTexCoord;
	return o;
}

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
#include "postprocess/common.hlsl"

Texture2D g_tColorBuffer < Attribute( "ColorBuffer" ); SrgbRead( true ); >;

CreateInputTexture2D( Lookup, Linear, 8, "None", "_color", ",0/,0/0", Default4( 0.5, 0.5, 0.5, 1.0 ) );
Texture2D g_tLookup < Channel( RGBA, Box( Lookup ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( False ); >;

SamplerState g_sLookup < Filter( BILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;

static const float SIZE = 33.0;

float3 ToPq( float3 v )
{
	float3 p = pow( max( v, 0.0 ), 0.1593017578 );
	return pow( ( 0.8359375 + 18.8515625 * p ) / ( 1.0 + 18.6875 * p ), 78.84375 );
}

float3 Slice( float2 rg, float slice )
{
	// Texel centres, so neighbouring slices never bleed into each other.
	float2 uv = float2( slice * SIZE + rg.x * ( SIZE - 1.0 ) + 0.5, rg.y * ( SIZE - 1.0 ) + 0.5 );
	return g_tLookup.SampleLevel( g_sLookup, uv / float2( SIZE * SIZE, SIZE ), 0 ).rgb;
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float4 color = g_tColorBuffer.Load( int3( i.vPositionSs.xy, 0 ) );
	float3 code = saturate( ToPq( color.rgb * g_flToneMapScalarLinear * 0.01 ) );

	float b = code.b * ( SIZE - 1.0 );
	float low = min( floor( b ), SIZE - 2.0 );
	float3 shown = lerp( Slice( code.rg, low ), Slice( code.rg, low + 1.0 ), b - low );

	// The frame is display linear from here.
	float3 linearShown = shown <= 0.04045 ? shown / 12.92 : pow( ( shown + 0.055 ) / 1.055, 2.4 );
	return float4( linearShown, color.a );
}

#endif // PS
