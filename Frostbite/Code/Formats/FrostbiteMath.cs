using System;

namespace Frostbite;

/// <summary>
/// What Frostbite's data needs from s&amp;box's math types beyond what they offer: rotations from radians and from basis rows,
/// a quaternion's length and dot product, and a matrix's translation.
/// </summary>
public static class FrostbiteMath
{
	const float Degrees = 180f / MathF.PI;

	/// <summary>
	/// A rotation of <paramref name="radians"/> about <paramref name="axis"/>: Frostbite's angles are in radians, s&amp;box's in degrees.
	/// </summary>
	public static Rotation FromAxisRadians( Vector3 axis, float radians ) => Rotation.FromAxis( axis, radians * Degrees );

	public static float Dot( Rotation a, Rotation b ) => a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w;

	public static float LengthSquared( this Rotation q ) => Dot( q, q );

	/// <summary>
	/// The rotation taking the unit axes to the rows of an orthonormal basis (Frostbite's LinearTransform: right, up, forward).
	/// </summary>
	public static Rotation FromBasis( Vector3 right, Vector3 up, Vector3 forward )
	{
		// Shepperd's method, choosing the largest of the four diagonal sums for stability.
		float m11 = right.x, m12 = right.y, m13 = right.z;
		float m21 = up.x, m22 = up.y, m23 = up.z;
		float m31 = forward.x, m32 = forward.y, m33 = forward.z;
		float trace = m11 + m22 + m33;
		if ( trace > 0 )
		{
			float s = MathF.Sqrt( trace + 1 ) * 2;
			return new Rotation( (m23 - m32) / s, (m31 - m13) / s, (m12 - m21) / s, 0.25f * s );
		}
		if ( m11 >= m22 && m11 >= m33 )
		{
			float s = MathF.Sqrt( 1 + m11 - m22 - m33 ) * 2;
			return new Rotation( 0.25f * s, (m12 + m21) / s, (m13 + m31) / s, (m23 - m32) / s );
		}
		if ( m22 > m33 )
		{
			float s = MathF.Sqrt( 1 + m22 - m11 - m33 ) * 2;
			return new Rotation( (m21 + m12) / s, 0.25f * s, (m32 + m23) / s, (m31 - m13) / s );
		}
		{
			float s = MathF.Sqrt( 1 + m33 - m11 - m22 ) * 2;
			return new Rotation( (m31 + m13) / s, (m32 + m23) / s, 0.25f * s, (m12 - m21) / s );
		}
	}

	extension( Matrix m )
	{
		/// <summary>
		/// Where a row-vector transform puts the origin.
		/// </summary>
		public Vector3 Translation => new( m.M41, m.M42, m.M43 );
	}
}
