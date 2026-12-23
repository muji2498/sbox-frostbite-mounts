using System;
using System.Linq;
using Frostbite.Dxbc;

namespace Frostbite.Fb2013;

/// <summary>
/// The G-buffer of the first Frostbite 3 games: the normal as 0.5 n + 0.5 with smoothness, then albedo's square root.
/// </summary>
public static class Fb2013GBuffer
{
	/// <summary>
	/// Reads a G-buffer pass (four targets) or a decal pass (two), which writes its coverage in alpha and is
	/// premultiplied when its colour is already scaled by it. Null, with why, for any other.
	/// </summary>
	public static GBufferTargets Read( Sm4Expressions e, out string why )
	{
		why = null;
		int targets = e.Shader.Outputs.Count( o => o.Name == "SV_Target" );
		if ( targets != 4 && targets != 2 ) { why = $"{targets} targets"; return null; }
		var o0 = e.Outputs[0];
		var o1 = e.Outputs[1];
		var result = new GBufferTargets { Blended = targets == 2 };
		int two = e.Const( 2 ), minusOne = e.Const( -1 );
		if ( result.Blended )
		{
			int coverage = result.Coverage = o1[3];
			bool premultiplied = IsScaledBy( e, o1[0], coverage );
			for ( int i = 0; i < 3; i++ )
			{
				int a = premultiplied ? e.Combine( ScalarOp.Div, o1[i], e.Combine( ScalarOp.Max, coverage, e.Const( 1e-4f ) ) ) : o1[i];
				result.Albedo[i] = e.Combine( ScalarOp.Mul, a, a );
				int n = IsScaledBy( e, o0[i], o0[3] ) ? e.Combine( ScalarOp.Div, o0[i], e.Combine( ScalarOp.Max, o0[3], e.Const( 1e-4f ) ) ) : o0[i];
				result.Normal[i] = e.Combine( ScalarOp.Mad, n, two, minusOne );
			}
			return result;
		}
		for ( int i = 0; i < 3; i++ )
		{
			result.Albedo[i] = e.Combine( ScalarOp.Mul, o1[i], o1[i] );
			result.Normal[i] = e.Combine( ScalarOp.Mad, o0[i], two, minusOne );
		}
		result.Smoothness = o0[3];
		return result;
	}

	// Fainter than this, with its textures white, a surface doesn't glow.
	const float Faint = 0.05f;

	/// <summary>
	/// Reads an emission pass: its glow as a factor of what it is where its textures are white, the colour its
	/// material's parameters give it. Null, with why, when it's as good as dark there.
	/// </summary>
	public static GBufferTargets ReadGlow( Sm4Expressions e, out string why )
	{
		why = null;
		var light = e.Outputs[0];
		var values = e.Evaluate( ( r, c ) => r is Sm4Expressions.CameraRegister or Sm4Expressions.TimeRegister ? 0 : new[] { 0.31f, 0.83f, 0.46f, 1f }[c], ( _, _, _, _, _ ) => 1 );
		var white = light.Take( 3 ).Select( x => float.IsFinite( values[x] ) ? Math.Max( values[x], 0 ) : 0 ).ToArray();
		if ( white.Max() < Faint ) { why = "too faint to glow"; return null; }
		var factor = new int[3];
		for ( int i = 0; i < 3; i++ )
		{
			// A colour it has none of follows its strongest, for when its parameters give it some.
			int from = white[i] > white.Max() * 1e-3f ? i : Array.IndexOf( white, white.Max() );
			factor[i] = e.Combine( ScalarOp.Mul, light[from], e.Const( 1 / white[from] ) );
			if ( !e.IsConst( e.Kill ) ) factor[i] = e.Combine( ScalarOp.Select, e.Kill, e.Zero, factor[i] );
		}
		return new GBufferTargets { Albedo = new[] { e.Zero, e.Zero, e.Zero }, Emission = factor };
	}

	// A pass that shows a picture of its own: the light it adds, as it is.
	public static GBufferTargets ReadPicture( Sm4Expressions e, out string why )
	{
		why = null;
		var light = e.Outputs[0].Take( 3 ).Select( x => e.Combine( ScalarOp.Max, x, e.Zero ) );
		if ( !e.IsConst( e.Kill ) ) light = light.Select( x => e.Combine( ScalarOp.Select, e.Kill, e.Zero, x ) );
		return new GBufferTargets { Albedo = new[] { e.Zero, e.Zero, e.Zero }, Emission = light.ToArray() };
	}

	/// <summary>
	/// Reads a pass drawn over the lit scene with light of its own (smoke on a distant card): one target, its alpha how
	/// much of it there is. Null, with why, for one that neither adds to what's behind it nor darkens it by that much.
	/// </summary>
	public static GBufferTargets ReadVeil( Sm4Expressions e, out string why )
	{
		why = null;
		var o = e.Outputs[0];
		int coverage = o[3];
		var absent = o.Take( 3 ).Select( x => e.Replace( x, node => node == coverage ? e.Zero : null ) ).ToArray();
		// Black and metal, it reflects none of the scene's light.
		var result = new GBufferTargets { Blended = true, Coverage = coverage, Albedo = new[] { e.Zero, e.Zero, e.Zero }, Metalness = e.One };
		if ( e.IsConst( coverage ) ) { why = "covers evenly"; return null; }
		if ( absent.All( x => x == e.Zero ) )
		{
			result.Emission = o.Take( 3 ).Select( x => e.Combine( ScalarOp.Max, x, e.Zero ) ).ToArray();
			return result;
		}
		if ( absent.All( x => x == e.One ) )
		{
			// What's behind is multiplied by it, here by its grey.
			int sum = e.Combine( ScalarOp.Add, e.Combine( ScalarOp.Add, o[0], o[1] ), o[2] );
			result.Through = e.Combine( ScalarOp.Sat, e.Combine( ScalarOp.Mul, sum, e.Const( 1 / 3f ) ) );
			return result;
		}
		why = "blends another way";
		return null;
	}

	// value = x * scale, as the shader wrote it.
	static bool IsScaledBy( Sm4Expressions e, int value, int scale )
	{
		var n = e.Nodes[value];
		return n.Op == ScalarOp.Mul && (n.A == scale || n.B == scale) || value == scale;
	}
}
