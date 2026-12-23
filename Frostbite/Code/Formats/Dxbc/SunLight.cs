using System;
using System.Collections.Generic;
using System.Linq;

namespace Frostbite.Dxbc;

/// <summary>
/// How a shader that lights its own surface answers the sun, from which what the surface is made of is read back: the
/// light it returns is a sum of products, and the one the sun enters only by its colour and how squarely it falls is
/// the surface's albedo.
/// </summary>
public sealed class SunLight( Sm4Expressions e )
{
	readonly Dictionary<int, bool> _sun = new();

	const int MostTerms = 512;

	// The share of its diffuse light a rough surface keeps, as 1 - this x its roughness.
	const float RoughLoss = 0.33775f;

	/// <summary>Whether a node is the sun's colour.</summary>
	public bool IsColor( int id ) => e.Nodes[id] is { Op: ScalarOp.Input, Register: Sm4Expressions.SunColorRegister };

	bool IsDirection( int id ) => e.Nodes[id] is { Op: ScalarOp.Input, Register: Sm4Expressions.SunRegister };

	bool ReadsSun( int id )
	{
		if ( _sun.TryGetValue( id, out bool reads ) ) return reads;
		return _sun[id] = e.Reach( new[] { id } ).Any( x => IsColor( x ) || IsDirection( x ) );
	}

	bool ReadsCamera( int id ) => e.Reach( new[] { id } ).Any( x => e.Nodes[x] is { Op: ScalarOp.Input, Register: Sm4Expressions.CameraRegister } );

	/// <summary>The normal the light is measured against: what's dotted with the sun's direction. Null when there's none.</summary>
	public int[] Normal( IEnumerable<int> light )
	{
		foreach ( var id in e.Reach( light ).OrderBy( x => x ) )
			if ( Dotted( id ) is { } normal ) return normal;
		return null;
	}

	// a.x b.x + a.y b.y + a.z b.z, as Dp3 is read, with the sun's direction as one and something else as the other.
	int[] Dotted( int id )
	{
		var normal = new[] { -1, -1, -1 };
		for ( int left = 3; left > 0; left-- )
		{
			var n = e.Nodes[id];
			if ( n.Op != (left > 1 ? ScalarOp.Mad : ScalarOp.Mul) ) return null;
			var (sun, other) = IsDirection( n.A ) ? (n.A, n.B) : (n.B, n.A);
			if ( !IsDirection( sun ) || ReadsSun( other ) ) return null;
			normal[e.Nodes[sun].Channel] = other;
			id = n.C;
		}
		return normal.Contains( -1 ) ? null : normal;
	}

	/// <summary>How smooth the surface is, from how much its roughness dims its diffuse light; -1 when it isn't said.</summary>
	public int Smoothness( IEnumerable<int> light )
	{
		foreach ( var id in e.Reach( light ).OrderBy( x => x ) )
			if ( Roughness( id ) is { } rough ) return e.Combine( ScalarOp.Add, e.One, e.Combine( ScalarOp.Neg, rough ) );
		return -1;
	}

	int? Roughness( int id )
	{
		var n = e.Nodes[id];
		bool Loss( int x ) => e.IsConst( x ) && MathF.Abs( e.Nodes[x].Value + RoughLoss ) < 1e-4f;
		if ( n.Op != ScalarOp.Mad || n.C != e.One ) return null;
		return Loss( n.B ) ? n.A : Loss( n.A ) ? n.B : null;
	}

	/// <summary>
	/// The albedo behind one channel of the light, linear; null when there's none to be found. <paramref name="scaled"/>
	/// is whether <paramref name="coverage"/> was already among what it's multiplied by, and is left out.
	/// </summary>
	public int? Diffuse( int light, int coverage, out bool scaled )
	{
		scaled = e.IsConst( coverage );
		var terms = Terms( light );
		if ( terms is null ) return null;
		var best = terms.Where( t => t.Any( IsColor ) && t.All( x => !ReadsSun( x ) || IsColor( x ) || IsFacing( x ) ) )
			.OrderBy( t => t.Any( x => !ReadsSun( x ) && ReadsCamera( x ) ) ).ThenBy( t => t.Count ).FirstOrDefault();
		// Nothing but a highlight: the surface is black, or clear.
		if ( best is null ) return e.Zero;
		int albedo = e.Const( MathF.PI );
		foreach ( var x in best )
		{
			if ( ReadsSun( x ) || Roughness( x ) is not null ) continue;
			if ( !scaled && x == coverage ) { scaled = true; continue; }
			albedo = e.Combine( ScalarOp.Mul, albedo, x );
		}
		return albedo;
	}

	// How squarely the sun falls on it, whether clamped or not, and whether it falls on it at all.
	bool IsFacing( int id )
	{
		var n = e.Nodes[id];
		return n.Op switch
		{
			ScalarOp.Sat or ScalarOp.Abs => IsFacing( n.A ),
			ScalarOp.Max or ScalarOp.Min => e.IsConst( n.A ) && IsFacing( n.B ) || e.IsConst( n.B ) && IsFacing( n.A ),
			_ => Dotted( id ) is not null,
		};
	}

	// What the sun enters into, multiplied out into products. Null when it's more than sums and products.
	List<List<int>> Terms( int id )
	{
		if ( !ReadsSun( id ) || IsColor( id ) || IsFacing( id ) ) return new() { new() { id } };
		var n = e.Nodes[id];
		switch ( n.Op )
		{
			case ScalarOp.Mul: return Product( n.A, n.B );
			case ScalarOp.Add: return Sum( Terms( n.A ), Terms( n.B ) );
			case ScalarOp.Mad: return Sum( Product( n.A, n.B ), Terms( n.C ) );
			case ScalarOp.Neg: return Product( e.Const( -1 ), n.A );
			case ScalarOp.Select when ReadsSun( n.A ):
				// Where the sun doesn't reach there's nothing.
				return n.B == e.Zero ? Terms( n.C ) : n.C == e.Zero ? Terms( n.B ) : new() { new() { id } };
			case ScalarOp.Select:
				return Sum( Product( e.Combine( ScalarOp.Select, n.A, e.One, e.Zero ), n.B ), Product( e.Combine( ScalarOp.Select, n.A, e.Zero, e.One ), n.C ) );
			case ScalarOp.Min or ScalarOp.Max when e.IsConst( n.B ): return Terms( n.A );
			case ScalarOp.Min or ScalarOp.Max when e.IsConst( n.A ): return Terms( n.B );
			default:
				return new() { new() { id } };
		}
	}

	List<List<int>> Product( int a, int b )
	{
		var x = Terms( a );
		var y = Terms( b );
		if ( x is null || y is null || x.Count * y.Count > MostTerms ) return null;
		return x.SelectMany( p => y.Select( q => p.Concat( q ).ToList() ) ).ToList();
	}

	static List<List<int>> Sum( List<List<int>> a, List<List<int>> b ) => a is null || b is null || a.Count + b.Count > MostTerms ? null : a.Concat( b ).ToList();
}
