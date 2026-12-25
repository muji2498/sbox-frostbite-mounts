// The light a game baked onto its levels' meshes. Each mesh has a part of a lightmap to itself, and its tint, which nothing
// colours by, says which: its place in the level's list of them, white for a mesh that has none.
#ifndef FROSTBITE_LIGHTMAP_HLSL
#define FROSTBITE_LIGHTMAP_HLSL

struct LightmapPlace
{
	// how much of the lightmap it takes up, and from where
	float2 Scale;
	float2 Offset;
	// the lightmap's textures: how bright the light is in sixteenths, the shares of it that are blue and red, the way it comes
	// from, and how much of the sky is seen; with no shares, the first is the light in its colours
	int Brightness;
	int Shares;
	int Direction;
	int Sky;
};

StructuredBuffer<LightmapPlace> g_LightmapPlaces < Attribute( "FrostbiteLightmapPlaces" ); >;
int g_nLightmapPlaces < Attribute( "FrostbiteLightmapPlaceCount" ); Default( 0 ); >;
// what the game's light is multiplied by to be the scene's
float g_flLightmapScale < Attribute( "FrostbiteLightmapScale" ); Default( 1 ); >;

#if ( PROGRAM == VFX_PROGRAM_VS )

// the place a tint names, -1 for none
int LightmapPlaceOf( float3 tint )
{
	int3 bytes = (int3)round( tint * 255 );
	int place = ( bytes.r << 16 ) | ( bytes.g << 8 ) | bytes.b;
	return place < g_nLightmapPlaces ? place : -1;
}

float2 LightmapUv( int place, float2 uv )
{
	return place < 0 ? 0 : uv * g_LightmapPlaces[place].Scale + g_LightmapPlaces[place].Offset;
}

#endif

#if ( PROGRAM == VFX_PROGRAM_PS )

SamplerState g_sLightmap < Filter( BILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;

// the light reaching a surface facing normal, the sky's with it, and in alpha how much of the sky it sees
float4 LightmapLight( int place, float2 uv, float3 normal )
{
	LightmapPlace at = g_LightmapPlaces[place];
	float3 light = Bindless::GetTexture2D( at.Brightness ).SampleLevel( g_sLightmap, uv, 0 ).rgb;
	float4 direction = Bindless::GetTexture2D( at.Direction ).SampleLevel( g_sLightmap, uv, 0 );
	float sky = at.Sky > 0 ? Bindless::GetTexture2D( at.Sky ).SampleLevel( g_sLightmap, uv, 0 ).r : 1;

	// the way it comes from is along Frostbite's x, y and z, which are the scene's y, z and x
	float3 facing = normal.yzx;
	if ( at.Shares > 0 )
	{
		// or along its z, y and x
		facing = normal.xzy;
		float2 shares = Bindless::GetTexture2D( at.Shares ).SampleLevel( g_sLightmap, uv, 0 ).rg;
		light = float3( shares.g, saturate( 1 - shares.r - shares.g ), shares.r ) * light.r * 16;
	}

	// how much a flat surface gets of it by facing as it does is in the light already, so that's taken out again
	float share = 0.5 + 0.5 * dot( facing, direction.xyz * 2 - 1 );
	return float4( light * ( share / max( direction.w, 0.0001 ) * g_flLightmapScale ), sky );
}

#endif

#endif
