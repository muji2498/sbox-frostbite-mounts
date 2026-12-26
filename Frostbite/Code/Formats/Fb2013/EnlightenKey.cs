using System;
using System.Collections.Generic;
using System.Linq;

namespace Frostbite.Fb2013;

/// <summary>
/// The key the game finds a placed mesh's part of a lightmap by: FNV-1 over the id of its mesh asset and where it stands in
/// whole numbers, its position in centimetres, its rotation as a quaternion in ten thousandths and its scale in hundredths.
/// Adapted from Rime's EnlightenInstanceKey.
/// </summary>
static class EnlightenKey
{
	const uint Seed = 2166136261, Prime = 16777619;
	const float Half = 0.4999f;

	// How far from the edge of a step a value may have been where the key was made.
	const float Edge = 0.03f;

	/// <summary>
	/// The keys a placement may have, more than one where a value is so near the edge of a step that rounding decides. The
	/// rotation is that of its rows as they are, or, with <paramref name="unscaled"/>, without the scale in them.
	/// </summary>
	public static IEnumerable<uint> Of( Guid mesh, Matrix transform, bool unscaled = false )
	{
		var values = Values( transform, unscaled );
		var steps = new List<int[]> { values.Select( v => (int)v ).ToArray() };
		for ( int i = 0; i < values.Length; i++ )
		{
			float edge = MathF.Round( values[i] );
			if ( MathF.Abs( values[i] - edge ) > Edge ) continue;
			foreach ( var step in steps.ToArray() )
			{
				// The step on the edge's other side; whole numbers are cut off towards zero.
				int below = (int)(edge - 0.5f), other = below != step[i] ? below : (int)(edge + 0.5f);
				if ( other == step[i] ) continue;
				var beside = step.ToArray();
				beside[i] = other;
				steps.Add( beside );
			}
		}
		var id = mesh.ToByteArray();
		return steps.Select( s => Hash( id, s ) );
	}

	static uint Hash( byte[] id, int[] values )
	{
		uint hash = Seed;
		foreach ( byte b in id ) hash = hash * Prime ^ b;
		foreach ( int value in values )
			for ( int shift = 0; shift < 32; shift += 8 ) hash = hash * Prime ^ (byte)(value >> shift);
		return hash;
	}

	static float[] Values( System.Numerics.Matrix4x4 m, bool unscaled )
	{
		var scale = new Vector3( new Vector3( m.M11, m.M12, m.M13 ).Length, new Vector3( m.M21, m.M22, m.M23 ).Length, new Vector3( m.M31, m.M32, m.M33 ).Length );
		var q = System.Numerics.Quaternion.CreateFromRotationMatrix( unscaled ? System.Numerics.Matrix4x4.CreateScale( 1 / scale.x, 1 / scale.y, 1 / scale.z ) * m : m );
		return new[]
		{
			m.M41 * 100, m.M42 * 100, m.M43 * 100, q.X * 10000, q.Y * 10000, q.Z * 10000, q.W * 10000, scale.x * 100, scale.y * 100, scale.z * 100,
		}.Select( v => v + Half ).ToArray();
	}
}
