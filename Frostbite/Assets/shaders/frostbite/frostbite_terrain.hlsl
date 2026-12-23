// What a terrain's program is made with (Frostbite.Levels.TerrainProgram): where on the ground a pixel is, how much of each layer is painted
// there, and the layers' textures. The map they're painted on is laid out by Frostbite.Levels.TerrainLayerMap.

#ifndef FROSTBITE_TERRAIN_HLSL
#define FROSTBITE_TERRAIN_HLSL

// the map's index, four bytes a number; its masks; and the colour laid over the ground
CreateInputTexture2D( TerrainIndex, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 0, 0, 0, 0 ) );
Texture2D g_tTerrainIndex < Channel( RGBA, Box( TerrainIndex ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( False ); >;
CreateInputTexture2D( TerrainMasks, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 0, 0, 0, 0 ) );
Texture2D g_tTerrainMasks < Channel( RGBA, Box( TerrainMasks ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( False ); >;
CreateInputTexture2D( TerrainColors, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 0.5, 0.5, 0.5, 1 ) );
Texture2D g_tTerrainColors < Channel( RGBA, Box( TerrainColors ), Linear ); OutputFormat( DXT1 ); SrgbRead( False ); >;

// the square of the world the masks cover, and the colour: least x and z in Frostbite's metres, and side; w: squares along the index's coarse
// grid, and along the colour's
float4 g_vTerrainArea < UiGroup( ",0/,0/0" ); Default4( 0, 0, 1, 1 ); >;
float4 g_vTerrainColorArea < UiGroup( ",0/,0/0" ); Default4( 0, 0, 1, 0 ); >;
// squares along a finer grid, the layers in a row, and where the rows and the colour's grid start
float4 g_vTerrainIndex < UiGroup( ",0/,0/0" ); Default4( 1, 1, 0, 0 ); >;
// pages along each picture, a page's width and how much of it at each edge is its neighbours'
float4 g_vTerrainMaskPages < UiGroup( ",0/,0/0" ); Default4( 1, 1, 0, 0 ); >;
float4 g_vTerrainColorPages < UiGroup( ",0/,0/0" ); Default4( 1, 1, 0, 0 ); >;

// the layers' textures, by their places in the bindless table
float4 g_vTerrainTextures0 < UiGroup( ",0/,0/0" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vTerrainTextures1 < UiGroup( ",0/,0/0" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vTerrainTextures2 < UiGroup( ",0/,0/0" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vTerrainTextures3 < UiGroup( ",0/,0/0" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vTerrainTextures4 < UiGroup( ",0/,0/0" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vTerrainTextures5 < UiGroup( ",0/,0/0" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vTerrainTextures6 < UiGroup( ",0/,0/0" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vTerrainTextures7 < UiGroup( ",0/,0/0" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vTerrainTextures8 < UiGroup( ",0/,0/0" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vTerrainTextures9 < UiGroup( ",0/,0/0" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vTerrainTextures10 < UiGroup( ",0/,0/0" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vTerrainTextures11 < UiGroup( ",0/,0/0" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vTerrainTextures12 < UiGroup( ",0/,0/0" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vTerrainTextures13 < UiGroup( ",0/,0/0" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vTerrainTextures14 < UiGroup( ",0/,0/0" ); Default4( 0, 0, 0, 0 ); >;
float4 g_vTerrainTextures15 < UiGroup( ",0/,0/0" ); Default4( 0, 0, 0, 0 ); >;

SamplerState g_sTerrainMap < Filter( BILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;

struct GroundPlace
{
	// in Frostbite's axes and metres
	float3 World;
	float3 Camera;
	// how the world moves a pixel to the right and down
	float3 Right;
	float3 Down;
	// how steeply the ground rises along x and z
	float2 Slope;
	// the colour laid over it, grey where there's none
	float3 Tint;
	// where in the index its layers are
	uint Row;
};

struct GroundLook
{
	float3 Albedo;
	float3 Normal;
	float Smoothness;
};

uint TerrainIndexAt( uint at )
{
	uint width, height;
	g_tTerrainIndex.GetDimensions( width, height );
	uint4 bytes = (uint4)( g_tTerrainIndex.Load( int3( at % width, at / width, 0 ) ) * 255.0 + 0.5 );
	return bytes.x | bytes.y << 8 | bytes.z << 16 | bytes.w << 24;
}

// The square of a grid a place is in, from 0 to 1 across what the grid covers.
uint2 GridSquare( float2 place, uint side ) { return (uint2)clamp( floor( place * side ), 0, side - 1.0 ); }

// A page's part of its picture at a place it covers: held is the page times 16 plus how many times the area is halved for it.
float2 PageUv( uint held, float2 place, float4 pages, Texture2D picture )
{
	uint width, height;
	picture.GetDimensions( width, height );
	uint page = held >> 4, across = (uint)pages.x;
	float2 within = frac( place * ( 1u << ( held & 15 ) ) ) * ( pages.y - 2 * pages.z ) + pages.z;
	return ( float2( page % across, page / across ) * pages.y + within ) / float2( width, height );
}

float3 GroundTint( float2 world )
{
	uint side = (uint)g_vTerrainColorArea.w;
	float2 place = ( world - g_vTerrainColorArea.xy ) / g_vTerrainColorArea.z;
	if ( side == 0 || any( place < 0 ) || any( place >= 1 ) ) return 0.5;
	uint2 square = GridSquare( place, side );
	uint held = TerrainIndexAt( (uint)g_vTerrainIndex.w + square.y * side + square.x );
	return held < 2 ? 0.5 : g_tTerrainColors.SampleLevel( g_sTerrainMap, PageUv( held - 2, place, g_vTerrainColorPages, g_tTerrainColors ), 0 ).rgb;
}

GroundPlace FindGround( float i[24] )
{
	GroundPlace at;
	at.World = float3( i[4], i[5], i[6] );
	at.Camera = float3( i[20], i[21], i[22] );
	at.Right = ddx( at.World );
	at.Down = ddy( at.World );
	at.Slope = -float2( i[17], i[19] ) / max( i[18], 0.01 );
	at.Tint = GroundTint( at.World.xz );

	uint coarse = (uint)g_vTerrainArea.w, fine = (uint)g_vTerrainIndex.x;
	uint2 square = GridSquare( ( at.World.xz - g_vTerrainArea.xy ) / g_vTerrainArea.z, coarse * fine );
	uint row = TerrainIndexAt( square.y / fine * coarse + square.x / fine );
	if ( ( row & 0x80000000u ) != 0 ) row = TerrainIndexAt( ( row & 0x7fffffffu ) + square.y % fine * fine + square.x % fine );
	at.Row = (uint)g_vTerrainIndex.z + row * (uint)g_vTerrainIndex.y;
	return at;
}

// How much of a layer is painted there, and whether it's the lowest; nothing once those above it leave nothing to show it in.
float GroundMask( GroundPlace at, uint layer, float rest, out bool lowest )
{
	lowest = false;
	[branch] if ( rest <= 0.01 ) return 0;
	uint held = TerrainIndexAt( at.Row + layer );
	lowest = ( held & 0x40000000u ) != 0;
	held &= 0x3fffffffu;
	[branch] if ( held < 2 ) return held;
	float2 place = ( at.World.xz - g_vTerrainArea.xy ) / g_vTerrainArea.z;
	return g_tTerrainMasks.SampleLevel( g_sTerrainMap, PageUv( held - 2, place, g_vTerrainMaskPages, g_tTerrainMasks ), 0 ).r;
}

float4 ReadGround( float index, float2 uv, float2 right, float2 down ) { return Bindless::GetTexture2D( (int)index ).SampleGrad( g_sProgram, uv, right, down ); }
float4 ReadGroundSrgb( float index, float2 uv, float2 right, float2 down ) { return Bindless::GetTexture2DSrgb( (int)index ).SampleGrad( g_sProgram, uv, right, down ); }

void Lay( inout GroundLook ground, float weight, float3 albedo, float3 normal, float smoothness )
{
	ground.Albedo += weight * albedo;
	ground.Normal += weight * normal;
	ground.Smoothness += weight * smoothness;
}

// The far look as the game's virtual texture would hold it.
GroundLook GroundStored( GroundLook ground )
{
	ground.Albedo = saturate( ground.Albedo );
	ground.Normal = clamp( ground.Normal, -1, 1 );
	ground.Smoothness = saturate( ground.Smoothness );
	return ground;
}

#endif
