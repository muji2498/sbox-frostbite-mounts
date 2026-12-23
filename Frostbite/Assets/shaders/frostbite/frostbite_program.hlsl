// A material's own pixel shader, read from the game and written back out as HLSL (Frostbite.Dxbc.GBufferProgram),
// run here for each pixel. The level's programs are compiled into copies of the shader that include this once it has
// loaded (FrostbiteShaderPrograms), their functions written in just before it: RunMaterial runs the one g_flProgram
// picks, and RunKill, all the depth pass has, only says whether a pixel is dropped. FROSTBITE_PROGRAMS is defined in
// such a copy; without it no program runs.
//
// A program reads i[]: UV (0, 1), second UV (2, 3), world position in Frostbite's axes and metres (4-6), vertex colour
// (7-10), tangent, binormal and normal in Frostbite's axes (11-13, 14-16, 17-19), camera position (20-22), time (23).
// It writes o[]: albedo (0-2), normal in Frostbite's axes (3-5), smoothness (6), coverage (7), dropped when not 0 (8), metalness
// (9), occlusion (10), the light it gives off (11-13), in the units of its game or as a factor of its material's glow, and how much of what's behind shows
// through (14).

#ifndef FROSTBITE_PROGRAM_HLSL
#define FROSTBITE_PROGRAM_HLSL

#include "frostbite/frostbite_program_inputs.hlsl"

struct ProgramResult
{
	bool Ran;
	float3 Albedo;
	// in s&box's world axes; zero when the program gives none
	float3 Normal;
	// -1 where the program gives none
	float Smoothness;
	float Opacity;
	// -1 where the program gives none
	float Metalness;
	float Occlusion;
	float3 Emission;
	float Through;
};

// Frostbite's world: y up, metres; s&box's x, y, z are its z, x, y, in inches.
float3 ToFrostbite( float3 v ) { return float3( v.y, v.z, v.x ); }
float3 FromFrostbite( float3 v ) { return float3( v.z, v.x, v.y ); }

// Runs the material's program; for depth and shadows, only to drop the pixels it cuts out.
ProgramResult RunProgram( float4 uvs, float3 positionWs, float4 color, float3 normalWs, float3 tangentUWs, float3 tangentVWs )
{
	ProgramResult result = (ProgramResult)0;
	result.Smoothness = -1;
	result.Opacity = 1;
	result.Metalness = -1;
	result.Occlusion = -1;
	result.Through = 0;
#ifdef FROSTBITE_PROGRAMS
	int id = (int)g_flProgram;
	if ( id < 0 ) return result;

	float i[24];
	float3 world = ToFrostbite( positionWs ) / 39.3701;
	float3 camera = ToFrostbite( g_vCameraPositionWs ) / 39.3701;
	float3 t = ToFrostbite( normalize( tangentUWs ) ), b = ToFrostbite( normalize( tangentVWs ) ), n = ToFrostbite( normalize( normalWs ) );
	i[0] = uvs.x; i[1] = uvs.y; i[2] = uvs.z; i[3] = uvs.w;
	i[4] = world.x; i[5] = world.y; i[6] = world.z;
	i[7] = color.x; i[8] = color.y; i[9] = color.z; i[10] = color.w;
	i[11] = t.x; i[12] = t.y; i[13] = t.z;
	i[14] = b.x; i[15] = b.y; i[16] = b.z;
	i[17] = n.x; i[18] = n.y; i[19] = n.z;
	i[20] = camera.x; i[21] = camera.y; i[22] = camera.z;
	i[23] = g_flTime;

	float o[15] = { 0, 0, 0, 0, 0, 0, -1, 1, 0, -1, -1, 0, 0, 0, -1 };
#if ( S_MODE_DEPTH )
	RunKill( id, i, o );
#else
	RunMaterial( id, i, o );
#endif
	if ( o[8] != 0 ) discard;

	result.Ran = true;
	result.Albedo = saturate( float3( o[0], o[1], o[2] ) );
	float3 fb = float3( o[3], o[4], o[5] );
	if ( dot( fb, fb ) > 1e-8 ) result.Normal = normalize( FromFrostbite( fb ) );
	result.Smoothness = o[6] >= 0 ? saturate( o[6] ) : -1;
	result.Opacity = saturate( o[7] );
	// what it doesn't cover, unless it says otherwise
	result.Through = o[14] >= 0 ? saturate( o[14] ) : 1 - result.Opacity;
	result.Metalness = o[9] >= 0 ? saturate( o[9] ) : -1;
	result.Occlusion = o[10] >= 0 ? saturate( o[10] ) : -1;
	result.Emission = max( float3( o[11], o[12], o[13] ), 0 ) * g_flProgramLuminance;
#endif
	return result;
}

#endif
