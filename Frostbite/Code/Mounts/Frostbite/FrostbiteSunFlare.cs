using System;
using System.Collections.Generic;
using Frostbite.Levels;
using Sandbox.Rendering;

namespace FrostbiteMounts;

/// <summary>
/// A level's sun flare.
/// </summary>
public sealed class FrostbiteSunFlare : BasePostProcess<FrostbiteSunFlare>
{
	public sealed record Element( SunFlareElement Data, Texture Mask, Texture Gradient, Texture Lookup );

	// The shader draws this many elements at most.
	public const int MaxElements = 6;

	const string ShaderPath = "shaders/frostbite/frostbite_sunflare.shader";

	// Textures and curves aren't serialised, so a copy of the level scene starts without them and finds them by Source.
	public List<Element> Elements { get; } = new();

	internal static readonly System.Collections.Concurrent.ConcurrentDictionary<string, List<Element>> Known = new();
	[Property] public string Source { get; set; }

	List<Element> Active => Elements.Count > 0 ? Elements : Source is not null && Known.TryGetValue( Source, out var known ) ? known : Elements;
	[Property] public Vector3 SunDirection { get; set; } = Vector3.Up;

	/// <summary>
	/// The sun's HDR colour.
	/// </summary>
	[Property] public Color SunColor { get; set; } = Color.White;

	/// <summary>
	/// A scale on the whole flare, for flare shaders that brighten their textures by a constant their files don't hold.
	/// </summary>
	[Property] public float Intensity { get; set; } = 1;

	/// <summary>
	/// The side of the square tested for the sun being hidden, in pixels of a 720 pixel high view.
	/// </summary>
	[Property] public float OccluderSize { get; set; } = 100;

	static Material _material;

	public override void Render()
	{
		var elements = Active;
		if ( elements.Count == 0 || !Camera.IsValid() ) return;
		if ( Vector3.Dot( Camera.WorldRotation.Forward, SunDirection ) <= 0.01f ) return;

		// Projected here: PointToScreenNormal gives (0, 0) for anything off the screen.
		float aspect = Screen.Width / MathF.Max( Screen.Height, 1 );
		var local = Camera.WorldRotation.Inverse * SunDirection.Normal;
		float tan = MathF.Tan( Camera.FieldOfView * MathF.PI / 360f );
		float tanX = Camera.FovAxis == CameraComponent.Axis.Vertical ? tan * aspect : tan;
		float tanY = tanX / aspect;
		var sun = new Vector2( 0.5f - 0.5f * local.y / local.x / tanX, 0.5f - 0.5f * local.z / local.x / tanY );
		float outside = MathF.Max( MathF.Abs( sun.x - 0.5f ), MathF.Abs( sun.y - 0.5f ) ) - 0.5f;
		float fade = Math.Clamp( 1 - outside * 4, 0, 1 );
		if ( fade <= 0 ) return;

		var fromMiddle = new Vector2( sun.x - 0.5f, sun.y - 0.5f ) * 2;
		float t = Math.Clamp( fromMiddle.Length, 0, 1 );
		float rayAngle = MathF.Atan2( -fromMiddle.y, -fromMiddle.x * aspect );

		// Attributes of this camera's own: the component's are shared by every camera it renders for, and the blit reads them after the last camera has set its sun.
		var attributes = new RenderAttributes();
		int count = 0;
		foreach ( var e in elements )
		{
			if ( count == MaxElements ) break;
			var d = e.Data;
			float alpha = Math.Clamp( SunFlareElement.Curve( d.AlphaScreenPosCurve, t ), 0, 1 ) * fade;
			float size = MathF.Max( SunFlareElement.Curve( d.SizeScreenPosCurve, t ), 0 );
			if ( alpha <= 0 || size <= 0 ) continue;

			var position = new Vector2( sun.x, sun.y ) + (new Vector2( 0.5f, 0.5f ) - new Vector2( sun.x, sun.y )) * 2 * d.RayDistance;
			float rotation = d.Rotation + (d.AlignedToRay ? rayAngle : 0) + SunFlareElement.Curve( d.RotationDistCurve, t ) * d.RotationDistMultiplier;

			attributes.Set( $"Flare{count}Position", new Vector4( position.x, position.y, d.Size.x * size, d.Size.y * size ) );
			attributes.Set( $"Flare{count}Rotation", new Vector4( rotation, alpha, 0, 0 ) );
			attributes.Set( $"Flare{count}SizeOccluder", ToVector4( d.SizeOccluderCurve ) );
			attributes.Set( $"Flare{count}AlphaOccluder", ToVector4( d.AlphaOccluderCurve ) );
			attributes.Set( $"Flare{count}Mask", e.Mask );
			attributes.Set( $"Flare{count}Gradient", e.Gradient );
			attributes.Set( $"Flare{count}Lookup", e.Lookup );
			count++;
		}
		if ( count == 0 ) return;

		attributes.Set( "FlareCount", (float)count );
		attributes.Set( "FlareSun", new Vector4( sun.x, sun.y, OccluderSize / 720f, 0 ) );
		attributes.Set( "FlareColor", new Vector4( SunColor.r, SunColor.g, SunColor.b, 0 ) * Intensity );

		_material ??= Material.FromShader( ShaderPath );
		var blit = BlitMode.Simple( _material, Stage.BeforePostProcess, 100 );
		blit.Attributes = attributes;
		Blit( blit, "Frostbite Sun Flare" );
	}

	static Vector4 ToVector4( Vector4 v ) => new( v.x, v.y, v.z, v.w );
}
