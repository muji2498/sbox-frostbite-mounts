// Lights what a decal's own program (frostbite_program.hlsl) gives, ready to blend over what's behind it: SrcBlend ONE,
// DstBlend INV_SRC_ALPHA.

#ifndef FROSTBITE_DECAL_HLSL
#define FROSTBITE_DECAL_HLSL

#include "frostbite/frostbite_indirect.hlsl"

float4 ShadeDecal( PixelInput i, ProgramResult program )
{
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

	LightIndirectly( m, i );

	return float4( ShadingModelStandard::Shade( i, m ).rgb * there, 1 - program.Through );
}

#endif
