// frostbite_scatter: a standalone module, the whole shader for Borealis.Vulkan.
// A Frostbite mesh scattered over the ground in great numbers (grass, plants, stones, pictures of distant trees), drawn as
// frostbite_model draws any other, but seen from both sides, turned to the camera where it's a picture, and swayed from its foot.

// HEADER: Description = "Frostbite scattered mesh";

#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
Mode( ToolsShadingComplexity, "tools_shading_complexity.shader" );
#include "common/features.hlsl"

#define S_ALPHA_TEST 1
#define S_TRANSLUCENT 0
#define S_RENDER_BACKFACES 1

// the mesh's second UV set in vTextureCoords.zw
#define S_UV2 1

#include "common/shared.hlsl"

#define CUSTOM_MATERIAL_INPUTS

struct VertexInput
{
	#include "common/vertexinput.hlsl"
	float4 vColor : COLOR0 < Semantic( Color ); >;
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
	// the mesh's own vertex colour, for its material's program
	float4 vMeshColor : TEXCOORD13;
};

// x: 1 when it always faces the camera; y: how much it sways in the wind; z: how far from the camera the first of its levels of
// squares is drawn, in inches
float4 g_vScatter < UiGroup( ",0/,0/0" ); Default4( 0, 0, 0, 0 ); >;
// the level's wind: xy the way it blows, z its strength, w 1 when set
float4 g_vFrostbiteWind < Attribute( "FrostbiteWind" ); Default4( 0, 0, 0, 0 ); >;

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "common/vertex.hlsl"

// A wave from 0 to 1 and back, its ends eased.
float SwayWave( float x )
{
	x = abs( frac( x + 0.5 ) * 2 - 1 );
	return x * x * ( 3 - 2 * x );
}

// A vertex's place from its foot, both in inches, bent over by the wind as far as it's high and kept as long as it was: gusts
// cross the ground, and every leaf flutters a little on its own.
float3 Swayed( float3 offset, float3 foot )
{
	bool windy = g_vFrostbiteWind.w > 0.5 && g_vFrostbiteWind.z > 0;
	float2 wind = windy ? g_vFrostbiteWind.xy * g_vFrostbiteWind.z : float2( 1.6, 1.2 );
	float strength = length( wind );
	float2 along = wind / max( strength, 1e-3 );
	float2 place = foot.xy / 39.3701;
	float gust = SwayWave( dot( place, along ) * 0.05 + dot( place, float2( -along.y, along.x ) ) * 0.017 - g_flTime * ( 0.1 + strength * 0.03 ) );
	float flutter = SwayWave( dot( offset, 1 ) / 39.3701 * 50 + g_flTime ) * 0.1;
	float2 bend = along * min( strength * 0.1, 1 ) * ( 0.4 + gust ) + flutter;
	float3 swayed = offset + float3( bend * offset.z * g_vScatter.y * 0.2, 0 );
	return swayed * length( offset ) / max( length( swayed ), 1e-3 );
}

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput o = ProcessVertex( v );
	o.vMeshColor = v.vColor;
	float3 foot = mul( GetTransformMatrix( v.nInstanceTransformID ), float4( 0, 0, 0, 1 ) );
	float3 offset = o.vPositionWs - foot;
	// the main view's camera, in its shadows' views too
	float2 fromCamera = foot.xy - g_vHighPrecisionLightingOffsetWs.xy;
	if ( g_vScatter.x > 0.5 )
	{
		// it stands unturned, along x and z
		float2 away = normalize( fromCamera );
		float3 right = float3( away.y, -away.x, 0 );
		offset = right * offset.x + float3( 0, 0, offset.z );
		o.vNormalWs = float3( -away, 0 );
		o.vTangentUWs = right;
		o.vTangentVWs = float3( 0, 0, -1 );
	}
	if ( g_vScatter.y > 0 ) offset = Swayed( offset, foot );
	// each level is drawn half as far as the one before it, and shrinks away over its last fifth; its tint's channels are the bits
	// of how many come before
	float reach = g_vScatter.z * exp2( -dot( step( 0.5, o.vVertexColor.rgb ), float3( 1, 2, 4 ) ) );
	offset *= saturate( ( 1 - length( fromCamera ) / reach ) * 5 );
	o.vVertexColor.rgb = 1;
	o.vPositionWs = foot + offset;
	o.vPositionPs = Position3WsToPs( o.vPositionWs );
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
