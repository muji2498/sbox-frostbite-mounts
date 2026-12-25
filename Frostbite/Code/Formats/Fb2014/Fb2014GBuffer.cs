using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Dxbc;
using Frostbite.Fb2013;
using Frostbite.Fb2017;

namespace Frostbite.Fb2014;

/// <summary>
/// The G-buffer of the 2014 Frostbite games: the normal as its place on a cube's face with smoothness, albedo with which
/// face, metalness with how much sky is seen, then the light the surface gives off and what it returns of the light
/// around it. The face is looked up in a cube map by the normal itself.
/// </summary>
public static class Fb2014GBuffer
{
	const string FaceLookup = "texture_normalBasisCubemapTexture";
	// Which face the normal of what's below, drawn already, lies on.
	const string FaceBelow = "texture_normalBasisGBufferTexture";
	// What a pass lit by more than its sun reads.
	static readonly string[] LevelLight = { "texture_outdoorLightShadowmap", "texture_forwardShading", "texture_lightMap" };
	// What any pass lit by its level reads.
	static readonly string[] AnyLight = { "texture_outdoorLight", "texture_forwardShading", "texture_lightMap", "texture_lightProbe" };
	// Scales what a pass gives to the brightness the camera sees: only one that gives light reads it.
	const string Exposure = "exposureMultipliers";

	// How bright the light around a surface is taken to be, the same from everywhere. No material's constant is likely to
	// be this: where it's found in an expression, that's the light.
	const float Around = 0.7310586f;

	/// <summary>The engine's own values, by the names shaders know them by, that a surface is read with.</summary>
	public static readonly IReadOnlyDictionary<string, Vector4> Constants = new Dictionary<string, Vector4>
	{
		[Exposure] = new( 1, 1, 1, 1 ),
		// The evenest term of the probes' light; how much sky they see is with it.
		["lightProbeShL2"] = new( Around, Around, Around, 1 ),
	};

	/// <summary>
	/// Whether a shader draws into what a terrain's ground is drawn from: into three targets or an empty one more, its normal
	/// on no face of a cube, neither its own nor that of what's below it.
	/// </summary>
	public static bool DrawsGround( Sm4Shader shader ) => shader.Outputs.Count( o => o.Name == "SV_Target" ) is 3 or 4
		&& !shader.Textures.Any( t => t.Name is FaceLookup or FaceBelow );

	/// <summary>Reads a pass that writes the whole G-buffer (four targets); null, with why, for any other.</summary>
	public static GBufferTargets Read( Sm4Expressions e, out string why )
	{
		why = null;
		int targets = e.Shader.Outputs.Count( o => o.Name == "SV_Target" );
		if ( targets != 4 ) { why = $"{targets} targets"; return null; }
		int[] normal = e.Outputs[0], albedo = e.Outputs[1], surface = e.Outputs[2], light = e.Outputs[3][..3];

		int around = e.Const( Around );
		return new GBufferTargets
		{
			Albedo = albedo[..3],
			Normal = Normal( e, albedo[3] ),
			Smoothness = normal[2],
			Metalness = surface[1],
			Occlusion = Returned( e, light[0], around ),
			Emission = e.Replace( light, id => id == around ? e.Zero : null ),
		};
	}

	/// <summary>Reads such a pass on level ground of a linear <paramref name="color"/>, whose look the engine keeps as in the first games.</summary>
	public static GBufferReader ReadOn( Vector3 color ) => Fb2013GBuffer.ReadOn( color, Read );

	/// <summary>
	/// What reads a pass that doesn't write the whole G-buffer, by what its shader writes and reads: one that packs a
	/// surface into integers, a decal, one that lights its surface itself by the sun alone, or one that's all its own light.
	/// Null for any other.
	/// </summary>
	public static GBufferReader ReaderOf( Sm4Shader shader )
	{
		var targets = shader.Outputs.Where( o => o.Name == "SV_Target" ).ToList();
		bool Reads( string[] names ) => shader.Textures.Any( t => names.Any( n => t.Name.StartsWith( n, StringComparison.Ordinal ) ) );
		return targets.Count switch
		{
			1 when targets[0].Integer => ReadPacked,
			1 when shader.Used.Contains( Exposure ) && !Reads( AnyLight ) => ReadGlow,
			3 when shader.Textures.Any( t => t.Name == FaceBelow ) => ReadDecal,
			2 when !Reads( LevelLight ) => Fb2017GBuffer.ReadLit,
			_ => null,
		};
	}

	/// <summary>Whether what a reader reads covers what's behind it.</summary>
	public static bool Covers( GBufferReader reader ) => reader == ReadPacked;

	/// <summary>Reads a pass blended into the G-buffer; null, with why, for any other.</summary>
	public static GBufferTargets ReadDecal( Sm4Expressions e, out string why ) => Fb2017GBuffer.ReadDecal( e, 3, out why );

	/// <summary>
	/// Reads a pass drawn over the lit scene with light of its own: one target, its alpha how much of what's behind it
	/// hides, or nothing where it only adds. Null, with why, for any other.
	/// </summary>
	public static GBufferTargets ReadGlow( Sm4Expressions e, out string why )
	{
		var o = e.Outputs[0];
		if ( o[3] != e.Zero ) return Fb2013GBuffer.ReadVeil( e, out why );
		why = null;
		// Black and metal, it reflects none of the scene's light.
		return new GBufferTargets
		{
			Blended = true,
			Coverage = e.Zero,
			Albedo = new[] { e.Zero, e.Zero, e.Zero },
			Metalness = e.One,
			Emission = o.Take( 3 ).Select( x => e.Combine( ScalarOp.Max, x, e.Zero ) ).ToArray(),
		};
	}

	/// <summary>
	/// Reads a pass that packs its surface into one target of four integers: blue over the normal's x, smoothness over its
	/// y, green over red, and metalness over the square root of its occlusion. Null, with why, for any other.
	/// </summary>
	public static GBufferTargets ReadPacked( Sm4Expressions e, out string why )
	{
		why = null;
		var packed = e.Outputs[0].Select( e.WholeOf ).ToArray();
		if ( packed.Contains( null ) ) { why = "not whole numbers"; return null; }
		var (blue, x) = Split( e, packed[0].Value, 512 );
		var (smoothness, y) = Split( e, packed[1].Value, 512 );
		var (green, red) = Split( e, packed[2].Value, 256 );
		var (metalness, rest) = Split( e, packed[3].Value, 2048 );
		var (occlusion, _) = Split( e, rest, 32 );
		int root = Unit( e, occlusion, 63 );
		var normal = Unfolded( e, Unit( e, x, 511 ), Unit( e, y, 511 ) );
		return new GBufferTargets
		{
			Albedo = new[] { Unit( e, red, 255.5f ), Unit( e, green, 255.5f ), Unit( e, blue, 127 ) },
			Normal = Fb2017GBuffer.Encoded( e, normal, x, y ) ?? normal,
			Smoothness = Unit( e, smoothness, 127 ),
			Metalness = Unit( e, metalness, 31 ),
			Occlusion = e.Combine( ScalarOp.Mul, root, root ),
		};
	}

	// What's packed above and below a power of two; one that's nothing leaves the other alone.
	static (int High, int Low) Split( Sm4Expressions e, int packed, int scale )
	{
		var n = e.Nodes[packed];
		bool Is( int id ) => e.IsConst( id ) && e.Nodes[id].Value == scale;
		if ( e.IsConst( packed ) ) return (e.Const( MathF.Floor( n.Value / scale ) ), e.Const( n.Value % scale ));
		if ( n.Op == ScalarOp.Mad && (Is( n.A ) || Is( n.B )) ) return (Is( n.A ) ? n.B : n.A, n.C);
		if ( n.Op == ScalarOp.Mul && (Is( n.A ) || Is( n.B )) ) return (Is( n.A ) ? n.B : n.A, e.Zero);
		if ( n.Op == ScalarOp.Add && (e.IsConst( n.A ) || e.IsConst( n.B )) )
		{
			var (added, other) = e.IsConst( n.A ) ? (n.A, n.B) : (n.B, n.A);
			if ( e.Nodes[added].Value >= scale ) return (e.Const( e.Nodes[added].Value / scale ), other);
			return (Split( e, other, scale ).High, added);
		}
		return (e.Zero, packed);
	}

	// A whole number as the 0 to 1 it was made from, before it was cut to one.
	static int Unit( Sm4Expressions e, int whole, float scale )
	{
		while ( e.Nodes[whole] is { Op: ScalarOp.Trunc or ScalarOp.Min or ScalarOp.Max } n )
			whole = n.Op != ScalarOp.Trunc && e.IsConst( n.A ) ? n.B : n.A;
		return e.Combine( ScalarOp.Mul, whole, e.Const( 1 / scale ) );
	}

	// A direction from its place on an octahedron laid flat, its lower half folded out over the corners.
	static int[] Unfolded( Sm4Expressions e, int u, int v )
	{
		int two = e.Const( 2 ), minusOne = e.Const( -1 );
		int Less( int a, int b ) => e.Combine( ScalarOp.Add, a, e.Combine( ScalarOp.Neg, b ) );
		int Abs( int a ) => e.Combine( ScalarOp.Abs, a );
		int x = e.Combine( ScalarOp.Mad, u, two, minusOne ), y = e.Combine( ScalarOp.Mad, v, two, minusOne );
		int z = Less( Less( e.One, Abs( x ) ), Abs( y ) );
		int below = e.Combine( ScalarOp.Lt, z, e.Zero );
		int Fold( int along, int other )
		{
			int over = Less( e.One, Abs( other ) );
			return e.Combine( ScalarOp.Select, below, e.Combine( ScalarOp.Select, e.Combine( ScalarOp.Ge, along, e.Zero ), over, e.Combine( ScalarOp.Neg, over ) ), along );
		}
		int a = Fold( x, y ), b = Fold( y, x );
		int length = e.Combine( ScalarOp.Rsq, e.Combine( ScalarOp.Mad, a, a, e.Combine( ScalarOp.Mad, b, b, e.Combine( ScalarOp.Mul, z, z ) ) ) );
		return new[] { e.Combine( ScalarOp.Mul, a, length ), e.Combine( ScalarOp.Mul, b, length ), e.Combine( ScalarOp.Mul, z, length ) };
	}

	static int[] Normal( Sm4Expressions e, int face )
	{
		var lookups = e.Shader.Textures.Where( t => t.Name == FaceLookup ).Select( t => t.Register ).ToHashSet();
		foreach ( int id in e.Reach( new[] { face } ) )
			if ( e.Nodes[id] is { Op: ScalarOp.Sample } lookup && lookups.Contains( lookup.Register ) ) return new[] { lookup.A, lookup.B, lookup.C };
		return new[] { -1, -1, -1 };
	}

	// How much of the light around it a surface returns: what that's multiplied by. -1 where it isn't by anything.
	static int Returned( Sm4Expressions e, int light, int around )
	{
		foreach ( int id in e.Reach( new[] { light } ) )
			if ( e.Nodes[id] is { Op: ScalarOp.Mul or ScalarOp.Mad } n && (n.A == around || n.B == around) ) return n.A == around ? n.B : n.A;
		return -1;
	}
}
