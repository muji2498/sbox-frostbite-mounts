// Frostbite sprite particles: camera-facing quads, every vertex of one carrying the whole particle, alpha-blended in the
// translucent layer.
// Each particle's sprite alpha goes through its alpha levels at its age: saturate((a - min) / ((max - min) * scale)).
// Its frame (and the next, for blending) is its own, picked from the sheet by the uv rects it carries.
// HEADER: Description = "Frostbite particle";
import sbox.surface.v1;

// What each vertex of a particle's quad carries, read from its stream by semantic: every vertex has the whole particle
// (its centre is its position), and its corner.
public struct FrostbiteParticleVaryings
{
	float4 Uvs : TEXCOORD0;      // the corner's uv in its frame (xy) and in the next (zw)
	float4 Corner : TEXCOORD1;   // xy: the corner (-1 or 1 each way); z: half the quad's width; w: its roll, radians
	float4 Tint : TEXCOORD2;     // colour and alpha
	float4 Levels : TEXCOORD3;   // alpha levels min, max and scale; w: how far into the next frame
}

[Translucent, Blend( BlendMode.Alpha ), NoDepthWrite, ShaderFlag( "translucent" ), ShaderFlag( "DoNotCastShadows" ),
	Features( FeatureSet.None )]
public struct FrostbiteParticle : ISurface
{
	public typealias Varyings = FrostbiteParticleVaryings;

	[Group( "Particle", 10 ), Srgb] Texture2D Sheet;
	// Inches over which it fades out where it meets the scene behind it.
	[Group( "Particle", 10 ), Range( 0, 256 )] float Feather = 24;
	// Drawn as its colour, unlit (fire, sparks).
	[Group( "Particle", 10 ), Range( 0, 1 )] float Emissive = 0;

	// From the particle's centre out to its corner, facing the camera.
	public void Vertex( inout WorldVertexInput v, inout Varyings values )
	{
		float3 toCamera = v.Camera - v.Position;
		float3 toward = dot( toCamera, toCamera ) > 1e-6 ? normalize( toCamera ) : float3( 1, 0, 0 );
		float3 up0 = abs( toward.z ) > 0.99 ? float3( 1, 0, 0 ) : float3( 0, 0, 1 );
		float3 right = normalize( cross( up0, toward ) );
		float3 up = cross( toward, right );
		float4 corner = values.Corner;
		float c = cos( corner.w ), sn = sin( corner.w );
		float2 k = float2( c * corner.x - sn * corner.y, sn * corner.x + c * corner.y ) * corner.z;
		v.Position += right * k.x + up * k.y;
		v.Normal = toward;
		v.TangentU = right;
		v.TangentV = up;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float4 levels = i.Varyings.Levels;
		float4 uvs = i.Varyings.Uvs;
		float4 tint = i.Varyings.Tint;
		float4 texel = i.Sample( Sheet, uvs.xy );
		if ( levels.w > 0 ) texel = lerp( texel, i.Sample( Sheet, uvs.zw ), levels.w );
		float alpha = saturate( ( texel.a - levels.x ) / max( 1e-3, ( levels.y - levels.x ) * levels.z ) );

		// Faded where it meets the opaque scene behind it, where the draw has the scene's depth (none reads as the near plane).
		float scene = length( i.ScenePosition - i.Camera );
		bool depth = scene > i.NearPlane * 2;
		float soft = Feather > 0 && depth ? saturate( ( scene - length( i.Position - i.Camera ) ) / Feather ) : 1;

		o.Albedo = texel.rgb * tint.rgb;
		o.Opacity = alpha * tint.a * soft;
		o.Normal = i.Normal;
		o.Roughness = 1;
		o.Metalness = 0;
		o.Specular = false;
		o.ScreenReflections = false;
		o.Unlit = Emissive > 0.5;
	}
}
