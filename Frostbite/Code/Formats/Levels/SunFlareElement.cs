namespace Frostbite.Levels;


/// <summary>
/// One sprite of a sun's lens flare.
/// </summary>
public sealed class SunFlareElement
{
	public string Shader { get; init; }
	public float RayDistance { get; init; }
	public Vector2 Size { get; init; }
	// The sprite's turn (radians), plus how much the distance curve turns it.
	public float Rotation { get; init; }
	public float RotationDistMultiplier { get; init; }
	public bool AlignedToRay { get; init; }

	public Vector4 SizeOccluderCurve { get; init; }
	public Vector4 SizeScreenPosCurve { get; init; }
	public Vector4 AlphaOccluderCurve { get; init; }
	public Vector4 AlphaScreenPosCurve { get; init; }
	public Vector4 RotationDistCurve { get; init; }

	// A cubic curve at t: x t^3 + y t^2 + z t + w.
	public static float Curve( Vector4 c, float t ) => ((c.x * t + c.y) * t + c.z) * t + c.w;
}
