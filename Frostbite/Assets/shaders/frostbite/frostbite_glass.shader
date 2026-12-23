// Frostbite window glass, a surface.
// The colour map is the grime on the glass, not its colour: the glass is nearly clear where the map is light,
// and darker, more opaque and duller where it's dark. Alpha-blended in the translucent layer, casting no shadow.
// HEADER: Description = "Frostbite glass";
import sbox.surface.v1;

[Translucent, Blend( BlendMode.Alpha ), NoDepthWrite, ShaderFlag( "translucent" ), ShaderFlag( "DoNotCastShadows" ),
	Features( FeatureSet.Common ), VertexLayout( VertexLayout.Common )]
public struct FrostbiteGlass : ISurface
{
	[Group( "Material", 10 ), Srgb, TextureAttribute( "RepresentativeTexture" )] Texture2D Color;

	[Group( "Glass", 20 ), Range( 0, 1 )] float ClearOpacity = 0.12;
	[Group( "Glass", 20 ), Range( 0, 1 )] float DirtOpacity = 0.5;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float3 color = i.Sample( Color, i.Uv ).rgb;

		// how dirty, from how dark the map is as it was painted (its sRGB read undone)
		float dirt = saturate( 1.0 - pow( saturate( dot( color, float3( 0.333, 0.333, 0.333 ) ) ), 1.0 / 2.2 ) );

		o.Albedo = color;
		o.Opacity = saturate( ClearOpacity + dirt * DirtOpacity );
		o.Roughness = lerp( 0.03, 0.5, dirt );
		o.Metalness = 0;

		// No indirect diffuse through it (a milky film on glass), and nothing behind it in the depth prepass to reflect
		o.Transmission = 0;
		o.ScreenReflections = false;
	}
}
