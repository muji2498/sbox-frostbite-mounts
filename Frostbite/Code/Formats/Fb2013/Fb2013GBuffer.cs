using System;
using System.Collections.Generic;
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
		return Read( e, targets == 2 );
	}

	static GBufferTargets Read( Sm4Expressions e, bool blended )
	{
		var o0 = e.Outputs[0];
		var o1 = e.Outputs[1];
		var result = new GBufferTargets { Blended = blended };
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

	// Where the engine keeps the look of the ground: the square root of its colour, and its normal's x in alpha; then its
	// normal's y in green, its smoothness in blue and its normal's z in alpha.
	const string GroundColor = "texture_virtualTextureAtlas0", GroundNormal = "texture_virtualTextureAtlas1";

	/// <summary>Whether a shader's texture is one the engine keeps the look of the ground in.</summary>
	public static bool IsGround( string texture ) => texture is GroundColor or GroundNormal;

	/// <summary>
	/// The colour, linear, of ground that leaves what stands on it as its own textures have it: they're multiplied by twice
	/// the square root of the ground's.
	/// </summary>
	public static readonly Vector3 PlainGround = new( 0.25f, 0.25f, 0.25f );

	/// <summary>
	/// Reads a pass that covers what's behind it, by four targets or by the first two of them, on level ground of a linear
	/// <paramref name="color"/>.
	/// </summary>
	public static GBufferReader ReadOn( Vector3 color ) => ReadOn( color, ReadCovering );

	static GBufferTargets ReadCovering( Sm4Expressions e, out string why )
	{
		why = e.Shader.Outputs.Count( o => o.Name == "SV_Target" ) is 2 or 4 ? null : "not a surface";
		return why is null ? Read( e, false ) : null;
	}

	/// <summary>The same for a pass whose targets <paramref name="surface"/> reads.</summary>
	public static GBufferReader ReadOn( Vector3 color, GBufferReader surface ) => ( Sm4Expressions e, out string why ) =>
	{
		if ( surface( e, out why ) is not { } result ) return null;
		var ground = new Dictionary<int, Vector4>();
		foreach ( var (register, _, name) in e.Shader.Textures )
			if ( name == GroundColor ) ground[register] = new( MathF.Sqrt( color.x ), MathF.Sqrt( color.y ), MathF.Sqrt( color.z ), 0.5f );
			else if ( name == GroundNormal ) ground[register] = new( 0, 1, 0, 0.5f );
		var placed = e.Replace( result.Albedo.Concat( result.Normal ).Append( result.Smoothness ).ToArray(),
			id => e.Nodes[id].Reads && ground.TryGetValue( e.Nodes[id].Register, out var held ) ? e.Const( held[e.Nodes[id].Channel] ) : null );
		(result.Albedo, result.Normal, result.Smoothness) = (placed[..3], placed[3..6], placed[6]);
		return result;
	};

	/// <summary>Whether a shader draws into what a terrain's ground is drawn from.</summary>
	public static bool DrawsGround( Sm4Shader shader ) => shader.Outputs.Count( o => o.Name == "SV_Target" ) == 3;

	/// <summary>
	/// Reads a pass that draws a decal into what a terrain's ground is drawn from: three targets, laid out for the
	/// compression that follows, their alpha its coverage. Null, with why, for any other.
	/// </summary>
	public static GBufferTargets ReadGround( Sm4Expressions e, out string why )
	{
		why = null;
		var o = e.Outputs;
		if ( e.Shader.Outputs.Count( x => x.Name == "SV_Target" ) != 3 ) { why = "not drawn into the ground"; return null; }
		int coverage = o[0][3], two = e.Const( 2 ), minusOne = e.Const( -1 );
		int Bare( int value ) => IsScaledBy( e, value, coverage ) ? e.Combine( ScalarOp.Div, value, e.Combine( ScalarOp.Max, coverage, e.Const( 1e-4f ) ) ) : value;
		int Squared( int value ) => e.Combine( ScalarOp.Mul, value, value );
		int Signed( int value ) => e.Combine( ScalarOp.Mad, value, two, minusOne );
		return new GBufferTargets
		{
			Blended = true,
			Coverage = coverage,
			Albedo = new[] { Squared( Bare( o[0][1] ) ), Squared( Bare( o[0][2] ) ), Squared( Bare( o[2][0] ) ) },
			Normal = new[] { Signed( Bare( o[0][0] ) ), Signed( Bare( o[1][2] ) ), Signed( Bare( o[1][0] ) ) },
			Smoothness = Bare( o[2][1] ),
		};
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

	/// <summary>
	/// Reads a pass that lights a surface itself as it draws it over the scene, in its level's sky light alone and that the
	/// same from everywhere (<see cref="EvenLight"/>): what it gives then is its colour.
	/// </summary>
	public static GBufferTargets ReadLit( Sm4Expressions e, out string why ) => Lit( e, e.Outputs[0], out why );

	static GBufferTargets Lit( Sm4Expressions e, int[] o, out string why )
	{
		why = null;
		int coverage = o[3];
		if ( coverage == e.Zero ) { why = "covers nothing"; return null; }
		// Scaled by its coverage already, or left for the blend to.
		bool scaled = o.Take( 3 ).All( x => e.Replace( x, node => node == coverage ? e.Zero : null ) == e.Zero );
		int over = e.Combine( ScalarOp.Max, coverage, e.Const( 1e-4f ) );
		return new GBufferTargets
		{
			Blended = true,
			Coverage = coverage,
			Albedo = o.Take( 3 ).Select( x => scaled ? e.Combine( ScalarOp.Div, x, over ) : x ).ToArray(),
		};
	}

	// How smooth water is.
	const float WaterSmoothness = 0.92f;

	/// <summary>
	/// What a water's shader finds in the engine's textures: the scene under it and the ground, both far down, the scene
	/// it mirrors, dark, and the length its normal is packed with, which is nothing to its direction.
	/// </summary>
	public static readonly IReadOnlyDictionary<string, float> AroundWater = new Dictionary<string, float>
	{
		["texture_depthBufferTexture"] = 1e4f,
		["texture_heightfieldAtlas"] = -1,
		["texture_planarReflectionTexture"] = 0,
		["texture_planarReflectionHBlurTexture"] = 0,
		["texture_planarReflectionVBlurTexture"] = 0,
		["texture_bestFitNormalScaleTexture"] = 1,
	};

	/// <summary>
	/// Reads a pass that draws water: its colour where it's deep and there's nothing to see in it, and its ripples. One
	/// that lights itself is read as <see cref="ReadLit"/> does.
	/// </summary>
	public static GBufferTargets ReadWater( Sm4Expressions e, out string why )
	{
		var around = e.Shader.Textures.Where( t => AroundWater.ContainsKey( t.Name ) ).ToDictionary( t => t.Register, t => e.Const( AroundWater[t.Name] ) );
		int[] Placed( params int[] roots ) => e.Replace( roots, id => e.Nodes[id].Reads && around.TryGetValue( e.Nodes[id].Register, out int value ) ? value : null );

		if ( e.Shader.Outputs.Count( x => x.Name == "SV_Target" ) != 1 )
		{
			if ( Read( e, out why ) is not { } surface ) return null;
			(surface.Albedo, surface.Normal, surface.Smoothness) = (Placed( surface.Albedo ), Placed( surface.Normal ), Placed( surface.Smoothness )[0]);
			return surface;
		}
		var (x, y) = Ripples( e );
		var o = Placed( e.Outputs[0].Append( x ).Append( y ).ToArray() );
		if ( Lit( e, o, out why ) is not { } result ) return null;
		// Its textures lie flat on the world.
		result.Normal = new[] { o[4], e.One, o[5] };
		result.Smoothness = e.Const( WaterSmoothness );
		return result;
	}

	// How a surface leans, along its textures' two axes, by all the normal maps it reads: the mean of them.
	static (int X, int Y) Ripples( Sm4Expressions e )
	{
		int two = e.Const( 2 ), minusOne = e.Const( -1 ), x = e.Zero, y = e.Zero, count = 0;
		for ( int i = 0, all = e.Nodes.Count; i < all; i++ )
		{
			// The compression keeps a normal's x in its alpha, times its red.
			if ( e.Nodes[i] is not { Op: ScalarOp.Mad } mad || mad.B != two || mad.C != minusOne || e.Nodes[mad.A] is not { Op: ScalarOp.Mul } mul ) continue;
			var (a, b) = (e.Nodes[mul.A], e.Nodes[mul.B]);
			if ( !a.Reads || !b.Reads || a.Register != b.Register || a.A != b.A || a.B != b.B || a.Channel + b.Channel != 3 || a.Channel * b.Channel != 0 ) continue;
			int green = e.Nodes.FindIndex( n => n == a with { Channel = 1 } );
			if ( green < 0 ) continue;
			x = e.Combine( ScalarOp.Add, x, i );
			y = e.Combine( ScalarOp.Add, y, e.Combine( ScalarOp.Mad, green, two, minusOne ) );
			count++;
		}
		int share = e.Const( 1f / Math.Max( count, 1 ) );
		return (e.Combine( ScalarOp.Mul, x, share ), e.Combine( ScalarOp.Mul, y, share ));
	}

	/// <summary>The light a white surface gives back whole, by the constants a shader knows it by.</summary>
	public static readonly IReadOnlyDictionary<string, Vector4> EvenLight = new Dictionary<string, Vector4>
	{
		["outdoorLightTopColor"] = new( MathF.PI, MathF.PI, MathF.PI, 0 ),
		["outdoorLightBottomColor"] = new( MathF.PI, MathF.PI, MathF.PI, 0 ),
	};

	// value = x * scale, as the shader wrote it.
	static bool IsScaledBy( Sm4Expressions e, int value, int scale )
	{
		var n = e.Nodes[value];
		return n.Op == ScalarOp.Mul && (n.A == scale || n.B == scale) || value == scale;
	}
}
