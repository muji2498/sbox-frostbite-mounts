// frostbite_model: a standalone module, the whole shader for Borealis.Vulkan (docs/reference/borealis-standalone-modules.md).
// Frostbite mesh shader (SWBF2, BF4...).
// Unpacks Frostbite's packed texture layouts:
//   g_tColor  : _cs  colour (rgb) + smoothness (a)    | _ca colour + cutout alpha | _d colour
//   g_tNormal : _nam normal (rg) + metal (b) + AO (a) | BC5/BC1 normal (rg) | BF4 NormalDXT5 normal (ag)

// HEADER: Description = "Frostbite model";

#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
Mode( ToolsShadingComplexity, "tools_shading_complexity.shader" );
#include "common/features.hlsl"

#ifndef S_ALPHA_TEST
#define S_ALPHA_TEST 1
#endif

#ifndef S_TRANSLUCENT
#define S_TRANSLUCENT 0
#endif

// the mesh's second UV set in vTextureCoords.zw
#define S_UV2 1

#include "common/shared.hlsl"

#define CUSTOM_MATERIAL_INPUTS

struct VertexInput
{
	#include "common/vertexinput.hlsl"
	// the mesh's own vertex colour; a swaying mesh's holds how much the wind moves the vertex (r) and its phase (g)
	float4 vColor : COLOR0 < Semantic( Color ); >;
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
	// the mesh's own vertex colour, for its material's program
	float4 vMeshColor : TEXCOORD13;
};

// a mesh's sway in the wind (its wiggle): x how much the wind moves it, y how fast it sways, z how far it bends over, w 1 when
// its vertex colours say how much each vertex moves
float4 g_vWiggle < UiGroup( ",0/,0/0" ); Default4( 0, 0, 0, 0 ); >;
// the level's wind: xy the way it blows, z its strength, w 1 when set
float4 g_vFrostbiteWind < Attribute( "FrostbiteWind" ); Default4( 0, 0, 0, 0 ); >;

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "common/vertex.hlsl"

// The level's wind as it moves a mesh: a light breeze where the level names none.
float2 SwayWind()
{
	bool windy = g_vFrostbiteWind.w > 0.5 && g_vFrostbiteWind.z > 0;
	return ( windy ? g_vFrostbiteWind.xy * g_vFrostbiteWind.z : float2( 1.6, 1.2 ) ) * g_vWiggle.x * 0.02;
}

// A wave from 0 to 1 and back, its ends eased.
float4 SwayWave( float4 x )
{
	x = abs( frac( x + 0.5 ) * 2 - 1 );
	return x * x * ( 3 - 2 * x );
}

// How far the wind moves a vertex, in inches of the world: shaken by as much as its colour says (none where it's fixed, all
// at a leaf's tip or a cloth's free edge), and bent over with its height where the mesh bends.
float3 Sway( float3 positionOs, float4 color )
{
	float2 wind = SwayWind();
	float3 position = positionOs / 39.3701;
	float phase = ( position.x + position.y + position.z + g_flTime + color.g ) * g_vWiggle.y;
	float4 waves = SwayWave( phase * float4( 0.8, 1, 4.1, 6.5 ) );
	float shake = ( waves.x + waves.y + ( waves.z + waves.w ) * length( wind ) ) * color.r * g_vWiggle.w;
	return float3( wind * ( shake + position.z * g_vWiggle.z ), 0 ) * 39.3701;
}

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput o = ProcessVertex( v );
	o.vMeshColor = v.vColor;
	if ( g_vWiggle.x > 0 )
	{
		o.vPositionWs += Sway( v.vPositionOs.xyz, v.vColor );
		o.vPositionPs = Position3WsToPs( o.vPositionWs );
	}
	return FinalizeVertex( o );
}

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
#include "common/pixel.hlsl"
#include "frostbite/frostbite_program.hlsl"

SamplerState g_sSampler0 < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;

CreateInputTexture2D( Color, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 0.6, 0.6, 0.6, 0.0 ) );
CreateInputTexture2D( Normal, Linear, 8, "None", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1.0, 0.0 ) );

Texture2D g_tColor  < Channel( RGBA, Box( Color ), Srgb );    OutputFormat( DXT5 ); SrgbRead( True ); >;
Texture2D g_tNormal < Channel( RGBA, Box( Normal ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
// terrain: a second layer drawn where the ground is steep
CreateInputTexture2D( SteepColor, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 0.5, 0.5, 0.5, 0.0 ) );
CreateInputTexture2D( SteepNormal, Linear, 8, "None", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1.0, 0.0 ) );
Texture2D g_tSteepColor  < Channel( RGBA, Box( SteepColor ), Srgb );    OutputFormat( DXT5 ); SrgbRead( True ); >;
Texture2D g_tSteepNormal < Channel( RGBA, Box( SteepNormal ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
// terrain: packed detail (red carries it) drawn as rgb = red * tint (the tint is pre-divided by red's mean); a: on
float4 g_vDetailTint < UiGroup( ",0/,0/0" ); Default4( 1, 1, 1, 0 ); >;
// painted concrete: the concrete in red, where it's painted white in green,
// StripeColor below that; on when alpha is set
float4 g_vStripeColor < UiGroup( ",0/,0/0" ); Default4( 1, 1, 1, 0 ); >;
float g_flSteep                  < UiGroup( ",0/,0/0" ); Default1( 0 ); Range1( 0, 1 ); >;
float g_flSteepNormalInAlphaGreen < UiGroup( ",0/,0/0" ); Default1( 0 ); Range1( 0, 1 ); >;

float g_flSmoothnessInAlpha < UiGroup( ",0/,0/0" ); Default1( 0 ); Range1( 0, 1 ); >;
float g_flPackedAoMetal     < UiGroup( ",0/,0/0" ); Default1( 0 ); Range1( 0, 1 ); >;
float g_flAlphaTest         < UiGroup( ",0/,0/0" ); Default1( 0 ); Range1( 0, 1 ); >;
float g_flNormalInAlphaGreen < UiGroup( ",0/,0/0" ); Default1( 0 ); Range1( 0, 1 ); >;
float g_flDefaultRoughness  < UiGroup( ",0/,0/0" ); Default1( 0.7 ); Range1( 0, 1 ); >;
// packed snow layers keep their detail in red and green with blue empty, and are drawn white
float g_flPackedSnow  < UiGroup( ",0/,0/0" ); Default1( 0 ); Range1( 0, 3 ); >; // 1: grey from red and green, 2: from red, 3: from blue
// a window shader's packed map on a facade: the colour in red, the glass's masks in green and blue.
// Drawn as dark blue-grey glass where the masks are and red is dark, smoother than the frames
float g_flPackedWindow < UiGroup( ",0/,0/0" ); Default1( 0 ); Range1( 0, 1 ); >;

// a colour recipe probed from the material's compiled shader (ShaderRecipe): albedo =
// g_vRecipe.rgb x each tap's factor, a tap one read of a texture at the UV, the second UV or the world position (in
// Frostbite's axes and metres): factor = mean + weight x (value - mean), the value a channel (by the UV's quadrant:
// u >= 0 v >= 0, u < 0, v < 0, both) or rgb (channel 4). g_vRecipe.w: the taps (0: off)
float4 g_vRecipe < UiGroup( ",0/,0/0" ); Default4( 1, 1, 1, 0 ); >;
CreateInputTexture2D( Tap0, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
CreateInputTexture2D( Tap1, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tTap0 < Channel( RGBA, Box( Tap0 ), Srgb ); OutputFormat( DXT5 ); SrgbRead( True ); >;
Texture2D g_tTap1 < Channel( RGBA, Box( Tap1 ), Srgb ); OutputFormat( DXT5 ); SrgbRead( True ); >;
// u and v: dot( xyz, source ) + w
float4 g_vTap0U < UiGroup( ",0/,0/0" ); Default4( 1, 0, 0, 0 ); >;
float4 g_vTap0V < UiGroup( ",0/,0/0" ); Default4( 0, 1, 0, 0 ); >;
float4 g_vTap1U < UiGroup( ",0/,0/0" ); Default4( 1, 0, 0, 0 ); >;
float4 g_vTap1V < UiGroup( ",0/,0/0" ); Default4( 0, 1, 0, 0 ); >;
// the channel and its mean per quadrant
float4 g_vTap0Channel < UiGroup( ",0/,0/0" ); Default4( 4, 4, 4, 4 ); >;
float4 g_vTap1Channel < UiGroup( ",0/,0/0" ); Default4( 4, 4, 4, 4 ); >;
float4 g_vTap0Mean < UiGroup( ",0/,0/0" ); Default4( 1, 1, 1, 1 ); >;
float4 g_vTap1Mean < UiGroup( ",0/,0/0" ); Default4( 1, 1, 1, 1 ); >;
// rgb's mean; a: 1 when it's read without sRGB decoding (masks)
float4 g_vTap0MeanRgb < UiGroup( ",0/,0/0" ); Default4( 1, 1, 1, 0 ); >;
float4 g_vTap1MeanRgb < UiGroup( ",0/,0/0" ); Default4( 1, 1, 1, 0 ); >;
// the weight per colour channel; w: the source (0 UV, 1 second UV, 2 world)
float4 g_vTap0Weight < UiGroup( ",0/,0/0" ); Default4( 1, 1, 1, 0 ); >;
float4 g_vTap1Weight < UiGroup( ",0/,0/0" ); Default4( 1, 1, 1, 0 ); >;

// the glow the material's emission pass adds, probed like the colour recipe: g_vEmission.rgb (linear, HDR) x one
// tap's factor. g_vEmission.w: 0 none, 1 uniform, 2 with the tap
float4 g_vEmission < UiGroup( ",0/,0/0" ); Default4( 0, 0, 0, 0 ); >;
CreateInputTexture2D( Emission, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tEmission < Channel( RGBA, Box( Emission ), Srgb ); OutputFormat( DXT5 ); SrgbRead( True ); >;
float4 g_vEmissionU < UiGroup( ",0/,0/0" ); Default4( 1, 0, 0, 0 ); >;
float4 g_vEmissionV < UiGroup( ",0/,0/0" ); Default4( 0, 1, 0, 0 ); >;
float4 g_vEmissionChannel < UiGroup( ",0/,0/0" ); Default4( 4, 4, 4, 4 ); >;
float4 g_vEmissionMean < UiGroup( ",0/,0/0" ); Default4( 1, 1, 1, 1 ); >;
float4 g_vEmissionMeanRgb < UiGroup( ",0/,0/0" ); Default4( 1, 1, 1, 0 ); >;
float4 g_vEmissionWeight < UiGroup( ",0/,0/0" ); Default4( 1, 1, 1, 0 ); >;
// an object's own glow colour, in place of the material's when w is 1: its variation's, or the level's logic driving it
float4 g_vGlow < Attribute( "FrostbiteGlow" ); Default4( 0, 0, 0, 0 ); >;

float3 SrgbEncode( float3 c ) { return c <= 0.0031308 ? c * 12.92 : 1.055 * pow( abs( c ), 1.0 / 2.4 ) - 0.055; }

float3 RecipeTap( Texture2D tex, float4 u, float4 v, float4 channels, float4 means, float4 meanRgb, float4 weight, float4 uvs, float3 world, uint quadrant )
{
	float3 source = weight.w > 1.5 ? world : weight.w > 0.5 ? float3( uvs.zw, 0 ) : float3( uvs.xy, 0 );
	float2 at = float2( dot( u.xyz, source ) + u.w, dot( v.xyz, source ) + v.w );
	float4 t = Tex2DS( tex, g_sSampler0, at );
	if ( meanRgb.a > 0.5 ) t.rgb = SrgbEncode( t.rgb );
	float channel = channels[quadrant];
	if ( channel > 3.5 ) return meanRgb.rgb + weight.xyz * ( t.rgb - meanRgb.rgb );
	float mean = means[quadrant];
	return mean + weight.xyz * ( t[(uint)channel] - mean );
}

// weapon specular maps: red gloss, green specular intensity (bright where the finish is worn to bare
// metal: edges, knurling), blue cavity occlusion. Its strong specular is drawn as metal of that brightness.
CreateInputTexture2D( Specular, Linear, 8, "None", "_spec", ",0/,0/0", Default4( 0.3, 0.04, 1.0, 0.0 ) );
Texture2D g_tSpecular < Channel( RGBA, Box( Specular ), Linear ); OutputFormat( DXT1 ); SrgbRead( False ); >;
float g_flSpecularMap < UiGroup( ",0/,0/0" ); Default1( 0 ); Range1( 0, 1 ); >;

// a placed mesh's packed specular map: its smoothness drawn as roughness.
// x: the channel (0 red, 1 green, 2 blue); y: 1 when stored as sRGB, which the game's GPU decoded; w: on
CreateInputTexture2D( Smoothness, Linear, 8, "None", "_spec", ",0/,0/0", Default4( 0.3, 0.3, 0.3, 0.0 ) );
Texture2D g_tSmoothness < Channel( RGBA, Box( Smoothness ), Linear ); OutputFormat( DXT1 ); SrgbRead( False ); >;
float4 g_vSmoothnessMap < UiGroup( ",0/,0/0" ); Default4( 1, 0, 0, 0 ); >;

float SrgbDecode( float c ) { return c <= 0.04045 ? c / 12.92 : pow( ( c + 0.055 ) / 1.055, 2.4 ); }

// sky occlusion: the play area's depth seen from straight above and from slanted directions round it, drawn when
// the level starts. Each map holds how far along its view the first thing stands; U and V place a surface in it, D
// gives the surface's own distance along the view (each a dot with the world position and 1), and -D.xyz points at the sky.
float g_flSkyOcclusion < Attribute( "FrostbiteSkyOcclusion" ); Default1( 0 ); >;
Texture2D g_tSkyOcclusion0 < Attribute( "FrostbiteSkyOcclusion0" ); SrgbRead( False ); >;
Texture2D g_tSkyOcclusion1 < Attribute( "FrostbiteSkyOcclusion1" ); SrgbRead( False ); >;
Texture2D g_tSkyOcclusion2 < Attribute( "FrostbiteSkyOcclusion2" ); SrgbRead( False ); >;
Texture2D g_tSkyOcclusion3 < Attribute( "FrostbiteSkyOcclusion3" ); SrgbRead( False ); >;
Texture2D g_tSkyOcclusion4 < Attribute( "FrostbiteSkyOcclusion4" ); SrgbRead( False ); >;
float4 g_vSkyOcclusionU0 < Attribute( "FrostbiteSkyOcclusionU0" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vSkyOcclusionV0 < Attribute( "FrostbiteSkyOcclusionV0" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vSkyOcclusionD0 < Attribute( "FrostbiteSkyOcclusionD0" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vSkyOcclusionU1 < Attribute( "FrostbiteSkyOcclusionU1" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vSkyOcclusionV1 < Attribute( "FrostbiteSkyOcclusionV1" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vSkyOcclusionD1 < Attribute( "FrostbiteSkyOcclusionD1" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vSkyOcclusionU2 < Attribute( "FrostbiteSkyOcclusionU2" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vSkyOcclusionV2 < Attribute( "FrostbiteSkyOcclusionV2" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vSkyOcclusionD2 < Attribute( "FrostbiteSkyOcclusionD2" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vSkyOcclusionU3 < Attribute( "FrostbiteSkyOcclusionU3" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vSkyOcclusionV3 < Attribute( "FrostbiteSkyOcclusionV3" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vSkyOcclusionD3 < Attribute( "FrostbiteSkyOcclusionD3" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vSkyOcclusionU4 < Attribute( "FrostbiteSkyOcclusionU4" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vSkyOcclusionV4 < Attribute( "FrostbiteSkyOcclusionV4" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vSkyOcclusionD4 < Attribute( "FrostbiteSkyOcclusionD4" ); Default4( 0, 0, 0, 0 ); >;

// what of the sky light still reaches a surface nothing above lets the sky see: light bounced in from round it
static const float SkyOcclusionFloor = 0.3;

// bounce probes: what's under cover is lit from a grid of probes over the play area. Each holds the light coming in,
// as irradiance facing n = base + ( dot( red, n ), dot( green, n ), dot( blue, n ) ), every value times 1 where
// there's a probe and 0 where there isn't, which base's alpha holds: filtered and divided by that, empty cells drop out.
float g_flBounce < Attribute( "FrostbiteBounce" ); Default1( 0 ); >;
float4 g_vBounceMins < Attribute( "FrostbiteBounceMins" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vBounceInvSize < Attribute( "FrostbiteBounceInvSize" ); Default4( 0, 0, 0, 0 ); >;
Texture3D g_tBounce0 < Attribute( "FrostbiteBounce0" ); SrgbRead( False ); >;
Texture3D g_tBounce1 < Attribute( "FrostbiteBounce1" ); SrgbRead( False ); >;
Texture3D g_tBounce2 < Attribute( "FrostbiteBounce2" ); SrgbRead( False ); >;
Texture3D g_tBounce3 < Attribute( "FrostbiteBounce3" ); SrgbRead( False ); >;
SamplerState g_sBounce < Filter( BILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); AddressW( CLAMP ); >;

// the probes' light reaching p facing normal, and in alpha how far there are probes round p to give it
float4 Bounce( float3 p, float3 normal )
{
	float3 uvw = ( p - g_vBounceMins.xyz ) * g_vBounceInvSize.xyz;
	if ( any( uvw < 0.0 ) || any( uvw > 1.0 ) ) return 0;
	float4 base = g_tBounce0.SampleLevel( g_sBounce, uvw, 0 );
	if ( base.a < 0.01 ) return 0;
	float3 r = g_tBounce1.SampleLevel( g_sBounce, uvw, 0 ).xyz;
	float3 g = g_tBounce2.SampleLevel( g_sBounce, uvw, 0 ).xyz;
	float3 b = g_tBounce3.SampleLevel( g_sBounce, uvw, 0 ).xyz;
	float3 light = max( ( base.rgb + float3( dot( r, normal ), dot( g, normal ), dot( b, normal ) ) ) / base.a, 0.0 );
	return float4( light, saturate( base.a * 2.0 ) );
}

// how far the engine's light probe volumes give p its indirect light
float ProbeCoverage( float3 p )
{
	float covered = 0;
	if ( DDGI::IsEnabled() )
	{
		[loop]
		for ( uint v = 0; v < DDGIVolumeCount && covered < 1.0; v++ )
			if ( DDGIVolumes[v].IsValid() ) covered = max( covered, DDGIVolumes[v].GetBlendWeight( p ) );
	}
	return covered;
}

// how much of one map's view of the sky reaches p, softened over the texels round it
float SkySeen( Texture2D map, float4 U, float4 V, float4 D, float3 p, float3 geometricNormal )
{
	uint w, h;
	map.GetDimensions( w, h );
	// a texel's width in inches: it sets how far a surface stands off itself before it's looked up
	float texel = 1.0 / max( length( U.xyz ) * w, 1e-6 );
	p += geometricNormal * ( texel * 1.5 + 2.0 );

	float2 uv = float2( dot( U.xyz, p ) + U.w, dot( V.xyz, p ) + V.w );
	if ( any( uv < 0.0 ) || any( uv > 1.0 ) ) return 1;
	float distance = dot( D.xyz, p ) + D.w - texel * 2.0 - 4.0;

	// a tent over the 3x3 texels round p
	float2 t = uv * float2( w, h ) - 0.5;
	int2 at = (int2)floor( t );
	float2 f = t - at;
	float wx[3] = { ( 1.0 - f.x ) * 0.5, 0.5, f.x * 0.5 };
	float wy[3] = { ( 1.0 - f.y ) * 0.5, 0.5, f.y * 0.5 };
	int2 last = int2( w, h ) - 1;
	float seen = 0;
	[unroll] for ( int y = 0; y < 3; y++ )
		[unroll] for ( int x = 0; x < 3; x++ )
		{
			float occluder = map.Load( int3( clamp( at + int2( x - 1, y - 1 ), 0, last ), 0 ) ).r;
			seen += ( distance <= occluder ? 1.0 : 0.0 ) * wx[x] * wy[y];
		}
	return seen;
}

// how much of the sky's light reaches p, facing normal: each map's view counts as far as it's above the horizon and the surface faces it
float SkyVisibility( float3 p, float3 normal, float3 geometricNormal )
{
	float4 D[5] = { g_vSkyOcclusionD0, g_vSkyOcclusionD1, g_vSkyOcclusionD2, g_vSkyOcclusionD3, g_vSkyOcclusionD4 };
	float seen[5] = {
		SkySeen( g_tSkyOcclusion0, g_vSkyOcclusionU0, g_vSkyOcclusionV0, g_vSkyOcclusionD0, p, geometricNormal ),
		SkySeen( g_tSkyOcclusion1, g_vSkyOcclusionU1, g_vSkyOcclusionV1, g_vSkyOcclusionD1, p, geometricNormal ),
		SkySeen( g_tSkyOcclusion2, g_vSkyOcclusionU2, g_vSkyOcclusionV2, g_vSkyOcclusionD2, p, geometricNormal ),
		SkySeen( g_tSkyOcclusion3, g_vSkyOcclusionU3, g_vSkyOcclusionV3, g_vSkyOcclusionD3, p, geometricNormal ),
		SkySeen( g_tSkyOcclusion4, g_vSkyOcclusionU4, g_vSkyOcclusionV4, g_vSkyOcclusionD4, p, geometricNormal ) };
	float total = 0, sum = 0;
	[unroll] for ( int k = 0; k < 5; k++ )
	{
		float3 toSky = -D[k].xyz;
		float weight = toSky.z * saturate( dot( normal, toSky ) * 0.5 + 0.5 );
		sum += seen[k] * weight;
		total += weight;
	}
	return total > 0 ? sum / total : 1;
}

// painted props: the colour map is a paint mask, green for PaintColor1, red for PaintColor2,
// BaseColor where neither, the grime in alpha
float g_flPaintMask   < UiGroup( ",0/,0/0" ); Default1( 0 ); Range1( 0, 1 ); >;
float4 g_vBaseColor   < UiGroup( ",0/,0/0" ); Default4( 0.2, 0.2, 0.2, 1 ); >;
float4 g_vPaintColor1 < UiGroup( ",0/,0/0" ); Default4( 0.5, 0.5, 0.5, 1 ); >;
float4 g_vPaintColor2 < UiGroup( ",0/,0/0" ); Default4( 0.5, 0.5, 0.5, 1 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 uv = i.vTextureCoords.xy;

	float4 color = Tex2DS( g_tColor, g_sSampler0, uv );
	float4 nrm   = Tex2DS( g_tNormal, g_sSampler0, uv );

	if ( g_flAlphaTest > 0.5 )
		clip( color.a - 0.5 );

	// two channel normal, reconstruct z
	float2 nxy = ( g_flNormalInAlphaGreen > 0.5 ? nrm.ag : nrm.rg ) * 2.0 - 1.0;
	float3 normalTs = float3( nxy, sqrt( saturate( 1.0 - dot( nxy, nxy ) ) ) );

	float3 albedo = g_flPackedSnow > 2.5 ? color.bbb : g_flPackedSnow > 1.5 ? color.rrr : g_flPackedSnow > 0.5 ? saturate( ( color.r + color.g ) * 0.5 * 1.9 ).xxx : color.rgb;
	float glass = 0;
	if ( g_flPackedWindow > 0.5 )
	{
		glass = saturate( max( color.g, color.b ) * ( 1.0 - color.r ) );
		albedo = color.rrr + glass * float3( 0.020, 0.027, 0.040 );
	}
	if ( g_vDetailTint.a > 0.5 )
		albedo = saturate( color.r * g_vDetailTint.rgb );
	if ( g_vStripeColor.a > 0.5 )
	{
		// the mask was authored as plain values: undo the colour map's sRGB read
		float painted = pow( saturate( color.g ), 1.0 / 2.2 );
		albedo = saturate( color.r * 1.4 * lerp( g_vStripeColor.rgb, float3( 0.8, 0.8, 0.8 ), painted ) );
	}
	if ( g_flPaintMask > 0.5 )
	{
		// the mask was authored as plain values: undo the colour map's sRGB read
		float2 paint = pow( saturate( color.rg ), 1.0 / 2.2 );
		float3 painted = lerp( lerp( g_vBaseColor.rgb, g_vPaintColor2.rgb, paint.x ), g_vPaintColor1.rgb, paint.y );
		albedo = saturate( painted * color.a * 2.0 );
	}

	if ( g_vRecipe.w > 0.5 )
	{
		// Frostbite's world: y up, metres (the mount maps x, y, z to s&box's y, z, x, in inches)
		float3 ws = i.vPositionWithOffsetWs + g_vCameraPositionWs;
		float3 world = float3( ws.y, ws.z, ws.x ) / 39.3701;
		uint quadrant = ( uv.x < 0 ? 1 : 0 ) + ( uv.y < 0 ? 2 : 0 );
		float3 made = g_vRecipe.rgb * RecipeTap( g_tTap0, g_vTap0U, g_vTap0V, g_vTap0Channel, g_vTap0Mean, g_vTap0MeanRgb, g_vTap0Weight, i.vTextureCoords, world, quadrant );
		if ( g_vRecipe.w > 1.5 )
			made *= RecipeTap( g_tTap1, g_vTap1U, g_vTap1V, g_vTap1Channel, g_vTap1Mean, g_vTap1MeanRgb, g_vTap1Weight, i.vTextureCoords, world, quadrant );
		albedo = saturate( made );
	}

	// the material's own shader, translated: what it gives stands in for the maps above (depth and shadows only need
	// what it cuts out)
	ProgramResult program = RunProgram( i.vTextureCoords, i.vPositionWithOffsetWs + g_vCameraPositionWs, i.vMeshColor, i.vNormalWs, i.vTangentUWs, i.vTangentVWs );
	bool programmed = program.Ran;
	if ( programmed ) albedo = program.Albedo;

	if ( g_flSteep > 0.5 )
	{
		// cliff where the surface leans past ~45 degrees, its edge broken up by the ground's own detail
		float up = normalize( i.vNormalWs ).z;
		float w = saturate( ( 0.74 - up ) * 7.0 + ( dot( albedo, 0.333 ) - 0.5 ) * 0.8 );
		float3 steepColor = Tex2DS( g_tSteepColor, g_sSampler0, uv * 0.5 ).rgb;
		float4 steepNrm = Tex2DS( g_tSteepNormal, g_sSampler0, uv * 0.5 );
		float2 sxy = ( g_flSteepNormalInAlphaGreen > 0.5 ? steepNrm.ag : steepNrm.rg ) * 2.0 - 1.0;
		float3 steepTs = float3( sxy, sqrt( saturate( 1.0 - dot( sxy, sxy ) ) ) );
		albedo = lerp( albedo, steepColor, w );
		normalTs = normalize( lerp( normalTs, steepTs, w ) );
	}

	Material m = Material::Init();
	m.Albedo           = albedo;
	m.Opacity          = 1;
	m.Roughness        = g_flSmoothnessInAlpha > 0.5 ? saturate( 1.0 - color.a ) : g_flDefaultRoughness;
	if ( g_vSmoothnessMap.w > 0.5 )
	{
		float smoothness = Tex2DS( g_tSmoothness, g_sSampler0, uv )[(uint)g_vSmoothnessMap.x];
		if ( g_vSmoothnessMap.y > 0.5 ) smoothness = SrgbDecode( smoothness );
		m.Roughness = saturate( 1.0 - smoothness );
	}
	m.Roughness        = lerp( m.Roughness, 0.12, glass );
	m.Metalness        = g_flPackedAoMetal > 0.5 ? nrm.b : 0;
	m.AmbientOcclusion = g_flPackedAoMetal > 0.5 ? nrm.a : 1;
	if ( g_flSpecularMap > 0.5 )
	{
		float3 spec = Tex2DS( g_tSpecular, g_sSampler0, uv ).rgb;
		// dielectrics reflect ~0.04; past that the specular is the metal's own colour, fully metal from 0.5
		float metal = saturate( ( spec.g - 0.04 ) / 0.46 );
		m.Albedo           = lerp( albedo, spec.ggg, metal );
		m.Metalness        = metal;
		m.Roughness        = saturate( 1.0 - spec.r );
		m.AmbientOcclusion = spec.b;
	}
	m.TintMask         = 1;
	m.Transmission     = 0;
	m.Emission         = float3( 0, 0, 0 );
	if ( g_vEmission.w > 0.5 )
	{
		float3 ws = i.vPositionWithOffsetWs + g_vCameraPositionWs;
		float3 world = float3( ws.y, ws.z, ws.x ) / 39.3701;
		uint quadrant = ( uv.x < 0 ? 1 : 0 ) + ( uv.y < 0 ? 2 : 0 );
		float3 glow = g_vGlow.w > 0.5 ? g_vGlow.rgb : g_vEmission.rgb;
		if ( programmed && g_flProgramGlow > 0.5 )
			glow *= program.Emission;
		else if ( g_vEmission.w > 1.5 )
			glow *= max( RecipeTap( g_tEmission, g_vEmissionU, g_vEmissionV, g_vEmissionChannel, g_vEmissionMean, g_vEmissionMeanRgb, g_vEmissionWeight, i.vTextureCoords, world, quadrant ), 0 );
		m.Emission = glow;
	}

	m.Normal        = TransformNormal( normalTs, i.vNormalWs, i.vTangentUWs, i.vTangentVWs );
	if ( programmed )
	{
		if ( dot( program.Normal, program.Normal ) > 0.5 ) m.Normal = program.Normal;
		if ( program.Smoothness >= 0 ) m.Roughness = saturate( 1.0 - program.Smoothness );
		m.Metalness = max( program.Metalness, 0 );
		m.AmbientOcclusion = program.Occlusion >= 0 ? program.Occlusion : 1;
		if ( g_flProgramGlow < 0.5 ) m.Emission += program.Emission;
	}
	{
		float3 geometricNormal = normalize( i.vNormalWs );
		float3 position = i.vPositionWithOffsetWs + g_vCameraPositionWs;
		float skyLight = 1.0;
		// the engine's light probes already know what stands over a surface
		float probed = ProbeCoverage( position );
		if ( g_flSkyOcclusion > 0.5 && probed < 1.0 )
			skyLight = lerp( lerp( SkyOcclusionFloor, 1.0, SkyVisibility( position, m.Normal, geometricNormal ) ), 1.0, probed );
		if ( g_flBounce > 0.5 )
		{
			// looked up off the surface, so a probe behind it counts for less
			float4 bounce = Bounce( position + geometricNormal * 40.0, m.Normal );
			// where there are probes their light stands in for the sky's, which keeps a little for reflections
			m.Emission += m.Albedo * ( 1.0 - m.Metalness ) * bounce.rgb * bounce.a;
			skyLight = lerp( skyLight, 0.1, bounce.a );
		}
		m.AmbientOcclusion *= skyLight;
	}
	m.WorldTangentU = i.vTangentUWs;
	m.WorldTangentV = i.vTangentVWs;
	m.TextureCoords = uv;
	// where a baked lightmap lights this from (Material::Init leaves it on a debug placeholder)
	m.LightmapUV    = i.vLightmapUV;

	return ShadingModelStandard::Shade( i, m );
}

#endif // PS

