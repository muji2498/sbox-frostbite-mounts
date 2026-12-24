// The light a Frostbite surface gets that doesn't come straight from the sun or a lamp: the sky's, as far as it's seen, what
// bounces in from round it, and what it reflects.
#ifndef FROSTBITE_INDIRECT_HLSL
#define FROSTBITE_INDIRECT_HLSL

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

// whether any of the level's rooms has a picture of itself to reflect
float g_flRooms < Attribute( "FrostbiteRooms" ); Default1( 0 ); >;

// the sky's picture has a box too, one far wider than this
static const float WidestRoom = 1000000;

// What a surface reflects beyond what the engine gives it, which hides as much of a reflection as it does of the sky's light:
// a room is all there, whatever is over it, and of the sky as much as is seen.
float3 Reflected( float4 positionSs, float3 position, Material m, float given, float skySeen )
{
	float level = sqrt( m.Roughness );
	float3 light = 0;
	float covered = 0;
	ClusterRange around = Cluster::Query( ClusterItemType_EnvMap, positionSs );
	ClusterForEach( around )
	{
		const uint map = around.Item;
		const EnvMapBlend blend = EnvMapBlend::At( map, mul( float4( position, 1 ), EnvMapWorldToLocal( map ) ).xyz );
		if ( !blend.Reaches() ) continue;
		float3 mirrored = CalcParallaxReflectionCubemapLocal( position, m.Normal, map );
		float3 facing = normalize( mul( float4( m.Normal, 0 ), EnvMapWorldToLocal( map ) ).xyz );
		float3 there = SampleEnvironmentMapLevel( normalize( lerp( mirrored, facing, level ) ), level, map, ClusterEnvMapTexture( map ) );
		float seen = EnvMapBoxMaxs( map ).x - EnvMapBoxMins( map ).x < WidestRoom ? 1 : skySeen;
		light = lerp( light, there * max( seen - given, 0 ), 1 - covered );
		if ( blend.Cover( covered ) ) break;
	}
	if ( DynamicReflections::IsEnabled() )
	{
		float4 screen = DynamicReflections::Sample( positionSs.xy, level );
		light = lerp( light, screen.rgb * ( 1 - given ), screen.a );
	}
	float across = saturate( dot( CalculatePositionToCameraDirWs( position ), m.Normal ) );
	return light * CalcBRDFReflectionFactor( across, m.Roughness, lerp( 0.04, m.Albedo, m.Metalness ) );
}

// Gives a material its indirect light, and takes off it what the engine would give it instead.
void LightIndirectly( inout Material m, PixelInput i )
{
	float3 geometricNormal = normalize( i.vNormalWs );
	float3 position = i.vPositionWithOffsetWs + g_vCameraPositionWs;
	float skyLight = 1.0;
	float skySeen = 0.0;
	float occlusion = m.AmbientOcclusion;
	bool beyond = g_flRooms > 0.5;
#ifdef FROSTBITE_LIGHTMAPPED
	if ( i.nBakedPlace >= 0 )
	{
		float4 baked = LightmapLight( i.nBakedPlace, i.vBakedUv, m.Normal );
	#if ( !S_TRANSLUCENT )
		occlusion *= ScreenSpaceAmbientOcclusion::Sample( i.vPositionSs - float4( g_vViewportOffset, 0, 0 ) );
	#endif
		// all that isn't straight from the sun or a lamp, in the sky light's place
		m.Emission += m.Albedo * ( 1.0 - m.Metalness ) * baked.rgb * occlusion;
		skyLight = 0;
		skySeen = baked.a;
		beyond = true;
	}
	else
#endif
	{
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
	}
	if ( beyond && !DepthNormals::WantsDepthNormals() )
		m.Emission += Reflected( i.vPositionSs, position, m, skyLight, skySeen ) * occlusion;
	m.AmbientOcclusion *= skyLight;
}

#endif
