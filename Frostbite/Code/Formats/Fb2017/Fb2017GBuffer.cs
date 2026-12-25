using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Dxbc;

namespace Frostbite.Fb2017;

/// <summary>
/// The G-buffer of the later Frostbite 3 games: the normal as its place on a cube's face with smoothness, albedo with
/// which face, metalness with reflectance and occlusion, then the light the surface gives off.
/// </summary>
public static class Fb2017GBuffer
{
	/// <summary>Reads a pass that writes the whole G-buffer (four targets); null, with why, for any other.</summary>
	public static GBufferTargets Read( Sm4Expressions e, out string why )
	{
		why = null;
		int targets = e.Shader.Outputs.Count( o => o.Name == "SV_Target" );
		if ( targets != 4 ) { why = $"{targets} targets"; return null; }
		int[] normal = e.Outputs[0], albedo = e.Outputs[1], surface = e.Outputs[2], light = e.Outputs[3];
		// Far off, some surfaces are drawn in a colour baked to their vertices, as bytes.
		if ( Painted( e, albedo[0] ) is not null ) { why = "its vertices' colour"; return null; }
		var decoded = Normal( e, normal[0], normal[1], albedo[3] );
		return new GBufferTargets
		{
			Albedo = albedo[..3],
			Normal = Encoded( e, decoded, normal[0], albedo[3] ) ?? decoded,
			Smoothness = normal[2],
			Metalness = surface[1],
			Occlusion = surface[3],
			Emission = light[..3],
		};
	}

	/// <summary>Reads a G-buffer pass whose albedo is the colour its mesh's vertices have, as bytes; null, with why, for any other.</summary>
	public static GBufferTargets ReadPainted( Sm4Expressions e, out string why )
	{
		why = null;
		if ( e.Shader.Outputs.Count( o => o.Name == "SV_Target" ) != 4 ) { why = "another kind of pass"; return null; }
		var albedo = e.Outputs[1][..3].Select( x => Painted( e, x ) ).ToArray();
		if ( albedo.Contains( null ) ) { why = "not its vertices' colour"; return null; }
		var normal = Normal( e, e.Outputs[0][0], e.Outputs[0][1], e.Outputs[1][3] );
		return new GBufferTargets
		{
			Albedo = albedo.Select( x => x.Value ).ToArray(),
			Normal = Encoded( e, normal, e.Outputs[0][0], e.Outputs[1][3] ) ?? normal,
			Smoothness = e.Outputs[0][2],
			Metalness = e.Outputs[2][1],
		};
	}

	static int? Painted( Sm4Expressions e, int albedo ) =>
		e.Nodes[albedo] is { Op: ScalarOp.Mul } n && e.Nodes[n.A].Op == ScalarOp.Input && e.IsConst( n.B ) && e.Nodes[n.B].Value == 1 / 255f ? n.A : null;

	/// <summary>
	/// Reads a pass blended into the G-buffer (four targets, its coverage in their alphas): a decal, or a stain that
	/// only multiplies the albedo under it. Null, with why, for any other.
	/// </summary>
	public static GBufferTargets ReadDecal( Sm4Expressions e, out string why ) => ReadDecal( e, 4, out why );

	/// <summary>The same, of a G-buffer whose decals write only so many of its targets.</summary>
	internal static GBufferTargets ReadDecal( Sm4Expressions e, int count, out string why )
	{
		why = null;
		int targets = e.Shader.Outputs.Count( o => o.Name == "SV_Target" );
		if ( targets != count ) { why = $"{targets} targets"; return null; }
		int coverage = e.Outputs[1][3];
		if ( e.IsConst( coverage ) ) { why = "blended by nothing"; return null; }
		int At( int root, int value ) => e.Replace( root, id => id == coverage ? value : null );

		var bare = e.Outputs[1][..3].Select( x => At( x, e.Zero ) ).ToArray();
		var full = e.Outputs[1][..3].Select( x => At( x, e.One ) ).ToArray();
		if ( bare.All( x => x == e.One ) )
			return new GBufferTargets
			{
				Blended = true,
				Albedo = new[] { e.Zero, e.Zero, e.Zero },
				Coverage = e.Zero,
				Through = Mean( e, e.Outputs[1] ),
			};
		// Scaled by its coverage, or left for the blend to scale.
		if ( !bare.All( x => x == e.Zero ) && !bare.SequenceEqual( full ) ) { why = "blended some other way"; return null; }

		// The normal turned onto the face of what's under it, whichever that is: each column of the turn gives one axis.
		var encoded = At( e.Outputs[0][0], e.One );
		var normal = Enumerable.Range( 0, 3 ).Select( axis => e.Combine( ScalarOp.Mad,
			e.Replace( encoded, id => e.Nodes[id] is { Op: ScalarOp.Input, Register: Sm4Expressions.FaceRegister } n ? n.Channel == axis * 4 ? e.One : e.Zero : null ), e.Const( 2 ), e.Const( -1 ) ) ).ToArray();
		return new GBufferTargets
		{
			Blended = true,
			Albedo = full,
			Normal = normal,
			Smoothness = At( e.Outputs[0][2], e.One ),
			Metalness = At( e.Outputs[2][1], e.One ),
			Coverage = coverage,
		};
	}

	/// <summary>
	/// Reads a pass that lights its surface itself: its light in the first target with how much it covers, in the second
	/// how much of what's behind shows through, where it has one. What the surface is follows from how it answers the sun.
	/// </summary>
	public static GBufferTargets ReadLit( Sm4Expressions e, out string why )
	{
		why = null;
		if ( e.Shader.Outputs.Any( o => o.Name == "SV_Target" && o.Index == 3 ) ) { why = "a G-buffer's"; return null; }
		bool clear = e.Shader.Outputs.Any( o => o.Name == "SV_Target" && o.Index == 1 );
		int[] light = e.Outputs[0];
		int coverage = light[3];
		var result = new GBufferTargets
		{
			// With no sun, nor the haze it lights on the way.
			Emission = light[..3].Select( x => e.Replace( x, id => e.Nodes[id] is { Op: ScalarOp.Input, Register: Sm4Expressions.SunColorRegister or Sm4Expressions.SunRegister } ? e.Zero : null ) ).ToArray(),
			Albedo = new[] { e.Zero, e.Zero, e.Zero },
			// One that drops its pixels instead, or is all there, isn't blended.
			Blended = clear || !e.IsConst( coverage ) && e.Kill == e.Zero,
			Through = clear ? Mean( e, e.Outputs[1] ) : -1,
		};
		if ( result.Through < 0 && result.Blended ) result.Through = e.Combine( ScalarOp.Add, e.One, e.Combine( ScalarOp.Neg, e.Combine( ScalarOp.Sat, coverage ) ) );

		var sun = new SunLight( e );
		bool lit = light[..3].Any( x => e.Reach( new[] { x } ).Any( sun.IsColor ) );
		if ( result.Blended ) result.Coverage = lit ? e.Combine( ScalarOp.Sat, coverage ) : e.Zero;
		if ( !lit )
		{
			result.Smoothness = result.Metalness = e.Zero;
			return result;
		}
		if ( sun.Normal( light[..3] ) is { } normal ) result.Normal = normal;
		result.Smoothness = sun.Smoothness( light[..3] );
		for ( int i = 0; i < 3; i++ )
		{
			if ( sun.Diffuse( light[i], coverage, out bool scaled ) is not { } albedo ) { why = "lit some other way"; return null; }
			if ( !scaled && result.Blended ) albedo = e.Combine( ScalarOp.Div, albedo, e.Combine( ScalarOp.Max, coverage, e.Const( 1e-3f ) ) );
			result.Albedo[i] = albedo;
		}
		return result;
	}

	static int Mean( Sm4Expressions e, int[] rgb ) =>
		rgb[0] == rgb[1] && rgb[1] == rgb[2] ? rgb[0] : e.Combine( ScalarOp.Mul, e.Combine( ScalarOp.Add, e.Combine( ScalarOp.Add, rgb[0], rgb[1] ), rgb[2] ), e.Const( 1 / 3f ) );

	// The normal a shader picked its face by, where that's among its own expressions: the same as the one decoded, for
	// far less work. Its components are what the face is picked by the magnitudes of.
	internal static int[] Encoded( Sm4Expressions e, int[] decoded, int u, int face )
	{
		var parts = e.Reach( new[] { u, face } ).Where( x => e.Nodes[x].Op == ScalarOp.Abs ).Select( x => e.Nodes[x].A ).Distinct().ToList();
		if ( parts.Count is < 3 or > 8 ) return null;
		var random = new Random( 5 );
		int[] found = null;
		for ( int trial = 0; trial < 6; trial++ )
		{
			var given = new Dictionary<(int, int), float>();
			float Any( int register, int channel ) => given.TryGetValue( (register, channel), out var value ) ? value : given[(register, channel)] = (float)random.NextDouble() * 2 - 1;
			var v = e.Evaluate( Any, ( register, _, _, _, channel ) => MathF.Abs( Any( -100 - register, channel ) ) );
			if ( decoded.Any( x => !float.IsFinite( v[x] ) ) ) return null;
			if ( found is null )
			{
				found = decoded.Select( x => parts.FirstOrDefault( p => MathF.Abs( v[p] - v[x] ) < 2e-3f, -1 ) ).ToArray();
				if ( found.Contains( -1 ) ) return null;
			}
			else if ( !Enumerable.Range( 0, 3 ).All( i => MathF.Abs( v[found[i]] - v[decoded[i]] ) < 2e-3f ) ) return null;
		}
		return found;
	}

	// The face is the normal's largest axis: 0 and 1 are +x and -x, 2 and 3 y, 4 and 5 z, each a sixth; on it lie the
	// two other components as a cube map has them, from which the third follows.
	static int[] Normal( Sm4Expressions e, int u, int v, int face )
	{
		int two = e.Const( 2 ), minusOne = e.Const( -1 ), zero = e.Zero, one = e.One;
		int Neg( int x ) => e.Combine( ScalarOp.Neg, x );
		int Pick( int test, int a, int b ) => e.Combine( ScalarOp.Select, test, a, b );
		int s = e.Combine( ScalarOp.Mad, u, two, minusOne ), t = e.Combine( ScalarOp.Mad, v, two, minusOne );
		int squared = e.Combine( ScalarOp.Mad, t, t, e.Combine( ScalarOp.Mul, s, s ) );
		int rest = e.Combine( ScalarOp.Sqrt, e.Combine( ScalarOp.Max, e.Combine( ScalarOp.Add, one, Neg( squared ) ), zero ) );
		int index = e.Combine( ScalarOp.Round, e.Combine( ScalarOp.Mul, face, e.Const( 6 ) ) );
		int half = e.Combine( ScalarOp.Mul, index, e.Const( 0.5f ) );
		int negative = e.Combine( ScalarOp.Ne, e.Combine( ScalarOp.Frac, half ), zero );
		int onZ = e.Combine( ScalarOp.Ge, index, e.Const( 4 ) ), onY = e.Combine( ScalarOp.Ge, index, two );
		int major = Pick( negative, Neg( rest ), rest );
		return new[]
		{
			Pick( onZ, Pick( negative, Neg( s ), s ), Pick( onY, s, major ) ),
			Pick( onZ, Neg( t ), Pick( onY, major, Neg( t ) ) ),
			Pick( onZ, major, Pick( onY, Pick( negative, Neg( t ), t ), Pick( negative, s, Neg( s ) ) ) ),
		};
	}
}
