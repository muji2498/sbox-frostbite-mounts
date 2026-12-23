// frostbite_decal: a standalone module, the whole shader for Borealis.Vulkan.
// A Frostbite surface its game blends over what's behind it (a film of water, a stain, a window, a glowing plane): its
// own pixel shader, translated (frostbite_program.hlsl), gives what it's made of, how much of it there is and how much
// shows through it.

// HEADER: Description = "Frostbite decal";

#include "sbox/pass.slangh"

Mode( Forward );
#include "common/features.hlsl"

// Every material of it turns this on: the engine draws a standalone module over the sky only by its feature.
Feature( F_TRANSLUCENT, 0..1, "Translucent" );
StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );

#define BLEND_MODE_ALREADY_SET 1
#define DEPTH_STATE_ALREADY_SET 1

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
	float4 vMeshColor : TEXCOORD13;
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "common/vertex.hlsl"

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput o = ProcessVertex( v );
	o.vMeshColor = v.vColor;
	return FinalizeVertex( o );
}

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
RenderState( BlendEnable, true );
// the light it adds, over as much of what's behind as it lets through
RenderState( SrcBlend, ONE );
RenderState( DstBlend, INV_SRC_ALPHA );
RenderState( DepthWriteEnable, false );
// drawn a little in front of the surface it lies on
RenderState( DepthBias, -16 );
RenderState( SlopeScaleDepthBias, -1.0 );

#include "common/pixel.hlsl"
#include "frostbite/frostbite_program.hlsl"

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	ProgramResult program = RunProgram( i.vTextureCoords, i.vPositionWithOffsetWs + g_vCameraPositionWs, i.vMeshColor, i.vNormalWs, i.vTangentUWs, i.vTangentVWs );
	// nothing to draw until its program is compiled in
	if ( !program.Ran ) discard;

	// a glow counts in full however little of the surface is there, so it's lit as a little at least
	float there = max( program.Opacity, 0.01 );

	Material m = Material::Init();
	m.Albedo           = program.Albedo * ( program.Opacity / there );
	m.Opacity          = 1;
	m.Roughness        = program.Smoothness >= 0 ? saturate( 1.0 - program.Smoothness ) : 0.5;
	m.Metalness        = max( program.Metalness, 0 );
	m.AmbientOcclusion = 1;
	m.TintMask         = 1;
	m.Transmission     = 0;
	m.Emission         = program.Emission / there;

	m.Normal        = dot( program.Normal, program.Normal ) > 0.5 ? program.Normal : normalize( i.vNormalWs );
	m.WorldTangentU = i.vTangentUWs;
	m.WorldTangentV = i.vTangentVWs;
	m.TextureCoords = i.vTextureCoords.xy;

	return float4( ShadingModelStandard::Shade( i, m ).rgb * there, 1 - program.Through );
}

#endif // PS
