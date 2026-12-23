// frostbite_sunflare: a standalone module, the whole shader for Borealis.Vulkan (docs/reference/borealis-standalone-modules.md).
// Frostbite sun flare (SunFlareComponentData), added over the HDR frame before bloom and tonemapping.
// Each element is a sprite: centre and size in FlareNPosition (screen uv; size in screen heights), turn and alpha
// in FlareNRotation, and cubic curves (x t^3 + y t^2 + z t + w) of how much of the sun is hidden for its size
// and alpha. Its colour is Gradient( Lookup( uv ).rg ) * Mask( uv ), all three read linear.
// How much of the sun is hidden: the share of a square around it, FlareSun.z screen heights across, that isn't sky.

// HEADER: Description = "Frostbite sun flare";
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
#include "common/classes/Depth.hlsl"

RenderState( BlendEnable, true );
RenderState( SrcBlend, ONE );
RenderState( DstBlend, ONE );

SamplerState g_sClamp < Filter( BILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;

float FlareCount < Attribute( "FlareCount" ); Default( 0.0f ); >;
float4 FlareSun < Attribute( "FlareSun" ); >;
float4 FlareColor < Attribute( "FlareColor" ); >;

// each element's values and textures (FrostbiteSunFlare sets them by these names)
float4 Flare0Position < Attribute( "Flare0Position" ); >;
float4 Flare0Rotation < Attribute( "Flare0Rotation" ); >;
float4 Flare0SizeOccluder < Attribute( "Flare0SizeOccluder" ); >;
float4 Flare0AlphaOccluder < Attribute( "Flare0AlphaOccluder" ); >;
Texture2D Flare0Mask < Attribute( "Flare0Mask" ); SrgbRead( false ); >;
Texture2D Flare0Gradient < Attribute( "Flare0Gradient" ); SrgbRead( false ); >;
Texture2D Flare0Lookup < Attribute( "Flare0Lookup" ); SrgbRead( false ); >;

float4 Flare1Position < Attribute( "Flare1Position" ); >;
float4 Flare1Rotation < Attribute( "Flare1Rotation" ); >;
float4 Flare1SizeOccluder < Attribute( "Flare1SizeOccluder" ); >;
float4 Flare1AlphaOccluder < Attribute( "Flare1AlphaOccluder" ); >;
Texture2D Flare1Mask < Attribute( "Flare1Mask" ); SrgbRead( false ); >;
Texture2D Flare1Gradient < Attribute( "Flare1Gradient" ); SrgbRead( false ); >;
Texture2D Flare1Lookup < Attribute( "Flare1Lookup" ); SrgbRead( false ); >;

float4 Flare2Position < Attribute( "Flare2Position" ); >;
float4 Flare2Rotation < Attribute( "Flare2Rotation" ); >;
float4 Flare2SizeOccluder < Attribute( "Flare2SizeOccluder" ); >;
float4 Flare2AlphaOccluder < Attribute( "Flare2AlphaOccluder" ); >;
Texture2D Flare2Mask < Attribute( "Flare2Mask" ); SrgbRead( false ); >;
Texture2D Flare2Gradient < Attribute( "Flare2Gradient" ); SrgbRead( false ); >;
Texture2D Flare2Lookup < Attribute( "Flare2Lookup" ); SrgbRead( false ); >;

float4 Flare3Position < Attribute( "Flare3Position" ); >;
float4 Flare3Rotation < Attribute( "Flare3Rotation" ); >;
float4 Flare3SizeOccluder < Attribute( "Flare3SizeOccluder" ); >;
float4 Flare3AlphaOccluder < Attribute( "Flare3AlphaOccluder" ); >;
Texture2D Flare3Mask < Attribute( "Flare3Mask" ); SrgbRead( false ); >;
Texture2D Flare3Gradient < Attribute( "Flare3Gradient" ); SrgbRead( false ); >;
Texture2D Flare3Lookup < Attribute( "Flare3Lookup" ); SrgbRead( false ); >;

float4 Flare4Position < Attribute( "Flare4Position" ); >;
float4 Flare4Rotation < Attribute( "Flare4Rotation" ); >;
float4 Flare4SizeOccluder < Attribute( "Flare4SizeOccluder" ); >;
float4 Flare4AlphaOccluder < Attribute( "Flare4AlphaOccluder" ); >;
Texture2D Flare4Mask < Attribute( "Flare4Mask" ); SrgbRead( false ); >;
Texture2D Flare4Gradient < Attribute( "Flare4Gradient" ); SrgbRead( false ); >;
Texture2D Flare4Lookup < Attribute( "Flare4Lookup" ); SrgbRead( false ); >;

float4 Flare5Position < Attribute( "Flare5Position" ); >;
float4 Flare5Rotation < Attribute( "Flare5Rotation" ); >;
float4 Flare5SizeOccluder < Attribute( "Flare5SizeOccluder" ); >;
float4 Flare5AlphaOccluder < Attribute( "Flare5AlphaOccluder" ); >;
Texture2D Flare5Mask < Attribute( "Flare5Mask" ); SrgbRead( false ); >;
Texture2D Flare5Gradient < Attribute( "Flare5Gradient" ); SrgbRead( false ); >;
Texture2D Flare5Lookup < Attribute( "Flare5Lookup" ); SrgbRead( false ); >;

float Curve( float4 c, float t ) { return ( ( c.x * t + c.y ) * t + c.z ) * t + c.w; }

// the share of the square around the sun that something stands in front of
float Hidden()
{
	float2 sunPx = FlareSun.xy * g_vViewportSize;
	float halfSide = 0.5 * FlareSun.z * g_vViewportSize.y;
	float far = 0.98 * g_flFarPlane;
	float hidden = 0;
	[unroll] for ( int y = 0; y < 5; y++ )
	[unroll] for ( int x = 0; x < 5; x++ )
	{
		float2 p = sunPx + ( float2( x, y ) / 4.0 - 0.5 ) * 2.0 * halfSide;
		// off screen counts as clear: there's nothing known in front of it
		if ( any( p < 0 ) || any( p >= g_vViewportSize ) ) continue;
		hidden += Depth::GetLinear( p ) < far ? 1.0 : 0.0;
	}
	return hidden / 25.0;
}

float3 Element( float2 uv, float hidden, float4 position, float4 rotation, float4 sizeOccluder, float4 alphaOccluder,
	Texture2D mask, Texture2D gradient, Texture2D lookup )
{
	float alpha = saturate( Curve( alphaOccluder, hidden ) ) * rotation.y;
	float2 size = position.zw * max( Curve( sizeOccluder, hidden ), 0 );
	if ( alpha <= 0 || any( size <= 0 ) ) return 0;

	// to the sprite's frame, in screen heights, turned by its rotation
	float2 d = ( uv - position.xy ) * float2( g_vViewportSize.x / g_vViewportSize.y, 1 );
	float s = sin( rotation.x ), c = cos( rotation.x );
	d = float2( c * d.x + s * d.y, -s * d.x + c * d.y );
	float2 local = d / size + 0.5;
	if ( any( local < 0 ) || any( local > 1 ) ) return 0;

	float2 l = lookup.SampleLevel( g_sClamp, local, 0 ).rg;
	float3 colour = gradient.SampleLevel( g_sClamp, l, 0 ).rgb * mask.SampleLevel( g_sClamp, local, 0 ).rgb;
	return colour * alpha;
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 uv = i.vPositionSs.xy / g_vViewportSize;
	float hidden = Hidden();
	int count = (int)FlareCount;

	float3 sum = 0;
	if ( count > 0 ) sum += Element( uv, hidden, Flare0Position, Flare0Rotation, Flare0SizeOccluder, Flare0AlphaOccluder, Flare0Mask, Flare0Gradient, Flare0Lookup );
	if ( count > 1 ) sum += Element( uv, hidden, Flare1Position, Flare1Rotation, Flare1SizeOccluder, Flare1AlphaOccluder, Flare1Mask, Flare1Gradient, Flare1Lookup );
	if ( count > 2 ) sum += Element( uv, hidden, Flare2Position, Flare2Rotation, Flare2SizeOccluder, Flare2AlphaOccluder, Flare2Mask, Flare2Gradient, Flare2Lookup );
	if ( count > 3 ) sum += Element( uv, hidden, Flare3Position, Flare3Rotation, Flare3SizeOccluder, Flare3AlphaOccluder, Flare3Mask, Flare3Gradient, Flare3Lookup );
	if ( count > 4 ) sum += Element( uv, hidden, Flare4Position, Flare4Rotation, Flare4SizeOccluder, Flare4AlphaOccluder, Flare4Mask, Flare4Gradient, Flare4Lookup );
	if ( count > 5 ) sum += Element( uv, hidden, Flare5Position, Flare5Rotation, Flare5SizeOccluder, Flare5AlphaOccluder, Flare5Mask, Flare5Gradient, Flare5Lookup );

	return float4( sum * FlareColor.rgb, 0 );
}

#endif // PS

