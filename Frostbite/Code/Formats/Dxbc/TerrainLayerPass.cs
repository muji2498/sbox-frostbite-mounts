using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Frostbite.Dxbc;

/// <summary>
/// A terrain shader taken apart into its layers. It draws a few layers over one another, each as far as its mask says, and a layer
/// looks the same in every shader that draws it: taken apart, a terrain needs one program a layer, whatever it lays over what.
/// The far pass gives the ground its look, and the near one adds what's only seen close up to what the far one made.
/// </summary>
public sealed class TerrainLayerPass
{
	/// <summary>
	/// A layer's part of a pass. <see cref="Cover"/> is how much of what's below it hides, 0 to 1; -1 for the layer below
	/// all the others, which nothing is under. <see cref="Look"/> is its linear albedo, its normal and its smoothness.
	/// </summary>
	public sealed record Layer( int Index, int Cover, int[] Look );

	// Inputs beyond the camera's: the layer's own mask; the far pass's result, for the near one; the terrain's own colour
	// over all its layers; the place in the world; and how steeply the ground rises there along x and z.
	public const int MaskRegister = -7, FarRegister = -8, TintRegister = -9, WorldRegister = -10, SlopeRegister = -11;
	public const int LookCount = 7;

	public Sm4Expressions Expressions { get; private init; }
	public List<Layer> Layers { get; } = new();
	/// <summary>What all its layers come to together, as a <see cref="Layer.Look"/>.</summary>
	public int[] Whole { get; private init; }
	// Its textures by register.
	public Dictionary<int, string> Textures { get; private init; }

	// The engine's own textures. Any other holds nothing: no hole blown in the ground, no reflection.
	internal const string Mask = "texture_maskMap";
	const string Heights = "texture_heightfieldAtlas", Tint = "texture_globalColorMap", FarColor = "texture_virtualTextureAtlas0", FarNormal = "texture_virtualTextureAtlas1";

	static string Bare( string variable ) => variable.StartsWith( "external_", StringComparison.Ordinal ) ? variable["external_".Length..] : variable;

	/// <summary>
	/// What a terrain shader's constants are for it to be given places in the world, and to read each layer's mask at a place of its own
	/// that says which it is; null for one that's something else.
	/// </summary>
	internal static float[] Placed( string variable )
	{
		var name = Bare( variable );
		const string before = "worldToMask", after = "UvTransform";
		if ( name.StartsWith( before, StringComparison.Ordinal ) && int.TryParse( name.AsSpan( before.Length, name.Length - before.Length - after.Length ), NumberStyles.Integer, CultureInfo.InvariantCulture, out int mask ) )
			return new float[] { 0, 0, mask, 0 };
		return name is "clipToWorldSpaceXzTransform" or "worldToHeightfieldUvTransform" ? new float[] { 1, 1, 0, 0 } : null;
	}

	public static bool IsNear( Sm4Shader shader ) => shader.Textures.Any( t => t.Name == FarColor );

	/// <summary>
	/// Takes a pass apart. <paramref name="masks"/> are the layers whose masks it reads, in its order. Null, with why, when
	/// it isn't laid out as layers over one another.
	/// </summary>
	public static TerrainLayerPass Read( SurfacePass pass, IReadOnlyList<byte> layers, IReadOnlyList<byte> masks, out string why )
	{
		why = null;
		var shader = pass.Read();
		if ( shader is null || shader.Stage != 0 ) { why = "no shader"; return null; }
		bool near = IsNear( shader );
		var names = shader.Textures.ToDictionary( t => t.Register, t => t.Name );

		float[] Constant( string variable )
		{
			if ( Placed( variable ) is { } placed ) return placed;
			var name = Bare( variable );
			if ( name == "heightmapWorldSizeY" ) return new float[] { 1 };
			// Heights a metre apart, in metres.
			if ( name == "heightfieldPixelSizeAndAspect" ) return new float[] { 1, 1, 1, 1 };
			return pass.Vectors.TryGetValue( name, out var v ) ? new[] { v.x, v.y, v.z, v.w } : shader.Variables.FirstOrDefault( x => x.Name == variable ).Default;
		}
		var e = Sm4Expressions.Read( shader, Constant );
		if ( e.Failure is not null ) { why = e.Failure; return null; }

		int? Given( int id )
		{
			var n = e.Nodes[id];
			if ( n.Op == ScalarOp.Input && n.Register >= 0 ) return World( n.Register, n.Channel );
			if ( !n.Reads || pass.Textures.ContainsKey( n.Register ) ) return null;
			return names.GetValueOrDefault( n.Register ) switch
			{
				Heights => n.Channel == 0 ? Height( n.A, n.B ) : e.Zero,
				Mask => n.Channel == 0 && e.IsConst( n.A ) ? e.Input( MaskRegister, (int)e.Nodes[n.A].Value ) : e.Zero,
				Tint => e.Input( TintRegister, n.Channel ),
				FarColor => e.Input( FarRegister, n.Channel ),
				FarNormal => e.Input( FarRegister, 4 + n.Channel ),
				_ => e.Zero,
			};
		}
		// The ground's height at a place a step or so away.
		int Height( int x, int z )
		{
			var at = e.Evaluate( ( _, _ ) => 0, ( _, _, _, _, _ ) => 0, Math.Max( x, z ) );
			return e.Combine( ScalarOp.Mad, e.Const( at[x] ), e.Input( SlopeRegister, 0 ),
				e.Combine( ScalarOp.Mad, e.Const( at[z] ), e.Input( SlopeRegister, 1 ), e.Input( WorldRegister, 1 ) ) );
		}
		// The first set of coordinates is the place along x and z, the second the whole of it.
		int World( int register, int component )
		{
			var input = shader.Inputs.FirstOrDefault( i => i.Register == register );
			if ( input is not { Name: "TEXCOORD", Index: 0 or 1 } ) return e.Zero;
			return e.Input( WorldRegister, input.Index == 0 && !near && component == 1 ? 2 : component );
		}

		var o = e.Outputs;
		// Written as square roots; what's under the root is what's wanted.
		int Square( int x ) => e.Nodes[x] is { Op: ScalarOp.Sqrt } root ? root.A : e.Combine( ScalarOp.Mul, x, x );
		int Signed( int x ) => e.Combine( ScalarOp.Mad, x, e.Const( 2 ), e.Const( -1 ) );
		int Unrooted( int x ) => e.Nodes[x] is { Op: ScalarOp.Mul } n && n.A == n.B ? Square( n.A ) : x;
		// The far pass's targets are laid out for the compression that follows it, the near one's as any surface's.
		GBufferTargets surface = null;
		if ( near && (surface = pass.Targets( e, out why )) is null ) return null;
		if ( near && surface.Normal[0] < 0 ) { why = "no normal"; return null; }
		var look = near ? surface.Albedo.Select( Unrooted ).Concat( surface.Normal ).Append( surface.Smoothness ).ToArray()
			: new[] { Square( o[0][1] ), Square( o[0][2] ), Square( o[2][0] ), Signed( o[0][0] ), Signed( o[1][2] ), Signed( o[1][0] ), o[2][1] };
		look = e.Replace( look, Given );

		var result = new TerrainLayerPass { Expressions = e, Textures = pass.Textures, Whole = look };
		var ordered = layers.OrderBy( l => l ).ToArray();

		// A layer that all but covers nothing is skipped: what's tested for it is the layer's weight, its cover times what those above it leave.
		var reached = e.Reach( look );
		var own = new Dictionary<int, HashSet<int>>();
		HashSet<int> MasksOf( int id ) => own.TryGetValue( id, out var known ) ? known
			: own[id] = e.Reach( new[] { id } ).Select( x => e.Nodes[x] ).Where( n => n is { Op: ScalarOp.Input, Register: MaskRegister } ).Select( n => masks[n.Channel] ).Select( x => (int)x ).ToHashSet();
		var covers = new Dictionary<int, int>();
		foreach ( var id in reached )
		{
			var n = e.Nodes[id];
			if ( n.Op != ScalarOp.Lt || !e.IsConst( n.A ) || e.Nodes[n.A].Value != Least ) continue;
			var read = MasksOf( n.B );
			// What's left for the lowest is tested too, and is all there is where no mask is set.
			if ( read.Count == 0 || e.Evaluate( ( _, _ ) => 0, ( _, _, _, _, _ ) => 0.5f, n.B )[n.B] > 0.5f ) continue;
			int layer = read.Min();
			int cover = -1;
			if ( read.Count == 1 ) cover = n.B;
			else if ( e.Nodes[n.B] is { Op: ScalarOp.Mul } product )
				cover = MasksOf( product.A ) is { Count: 1 } a && a.Contains( layer ) ? product.A : MasksOf( product.B ) is { Count: 1 } b && b.Contains( layer ) ? product.B : -1;
			if ( cover < 0 || covers.ContainsKey( layer ) ) continue;
			covers[layer] = cover;
		}

		var shown = e.Reach( look ).Select( x => e.Nodes[x] ).Where( n => n is { Op: ScalarOp.Input, Register: MaskRegister } ).Select( n => masks[n.Channel] ).ToHashSet();
		look = Unfolded( e, look, covers.Values );
		foreach ( var layer in ordered )
		{
			bool lowest = !covers.ContainsKey( layer );
			// One that shows only where the ground is blown up covers nothing.
			if ( lowest && result.Layers.Count > 0 && !shown.Contains( layer ) ) continue;
			if ( lowest && result.Layers.Count > 0 ) { why = $"layer {layer} isn't told from what's under it"; return null; }
			var alone = e.Replace( look, id => covers.FirstOrDefault( c => c.Value == id ) is { Value: > 0 } c ? c.Key == layer ? e.One : e.Zero : null );
			// Every layer's own mask is its first.
			int? OwnMask( int id ) => e.Nodes[id] is { Op: ScalarOp.Input, Register: MaskRegister } m ? masks[m.Channel] == layer ? e.Input( MaskRegister, 0 ) : e.Zero : null;
			result.Layers.Add( new Layer( layer, lowest ? -1 : e.Replace( new[] { covers[layer] }, OwnMask )[0], e.Replace( alone, OwnMask ) ) );
		}
		return result;
	}

	// A cover that's a product is also multiplied straight into sums: those are written out with the cover in them.
	static int[] Unfolded( Sm4Expressions e, int[] roots, IEnumerable<int> covers )
	{
		int Bare( int id ) => e.Nodes[id].Op == ScalarOp.Neg ? e.Nodes[id].A : id;
		var products = new Dictionary<(int, int), int>();
		foreach ( int id in covers )
			if ( e.Nodes[id] is { Op: ScalarOp.Mul } n ) products[(n.A, n.B)] = products[(n.B, n.A)] = id;
		if ( products.Count == 0 ) return roots;
		while ( true )
		{
			var written = e.Replace( roots, id =>
			{
				var n = e.Nodes[id];
				if ( n.Op != ScalarOp.Mad || !products.TryGetValue( (Bare( n.A ), Bare( n.B )), out int cover ) ) return null;
				bool less = Bare( n.A ) != n.A != (Bare( n.B ) != n.B);
				return e.Combine( ScalarOp.Add, less ? e.Combine( ScalarOp.Neg, cover ) : cover, n.C );
			} );
			if ( written.SequenceEqual( roots ) ) return roots;
			roots = written;
		}
	}

	const float Least = 0.01f;
}
