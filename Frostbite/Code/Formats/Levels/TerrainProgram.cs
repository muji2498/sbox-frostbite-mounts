using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Frostbite.Dxbc;

namespace Frostbite.Levels;

/// <summary>
/// A terrain's ground as one program: at each pixel its layers from the top down, each as far as it covers what's under it, first
/// as they look from afar and then, close to the camera, their near looks over that. The game draws the far looks into a virtual texture
/// and the near ones over it.
/// </summary>
public sealed class TerrainProgram : IPixelProgram
{
	/// <summary>As many textures as frostbite_terrain.hlsl has places for.</summary>
	public const int MaxTextures = 64;

	// A layer that would show less than this isn't drawn.
	public const float Least = 0.01f;

	public string[] Textures { get; }

	/// <summary>Which of them are read as sRGB.</summary>
	public bool[] Srgb { get; }

	readonly TerrainLayers _layers;
	// Each layer's place in the rows of the map; -1 for one that's painted nowhere.
	readonly byte[] _painted;

	/// <summary>
	/// A program of <paramref name="layers"/>, whose masks are given in the order of <paramref name="painted"/>. Null when they read more
	/// textures than there are places for.
	/// </summary>
	public static TerrainProgram Create( TerrainLayers layers, byte[] painted, Func<string, bool> srgb )
	{
		var program = new TerrainProgram( layers, painted, srgb );
		return program.Textures.Length <= MaxTextures ? program : null;
	}

	TerrainProgram( TerrainLayers layers, byte[] painted, Func<string, bool> srgb )
	{
		(_layers, _painted) = (layers, painted);
		Textures = Drawn.SelectMany( l => new[] { l.Layer.Far, l.Layer.Near } ).Where( l => l is not null )
			.SelectMany( l => l.Pass.Expressions.Reach( Roots( l ) ).Select( x => l.Pass.Expressions.Nodes[x] ).Where( n => n.Reads ).Select( n => l.Pass.Textures[n.Register] ) )
			.Distinct().OrderBy( t => t, StringComparer.Ordinal ).ToArray();
		Srgb = Textures.Select( srgb ).ToArray();
	}

	static IEnumerable<int> Roots( TerrainLayers.Look look ) => look.Cover < 0 ? look.Values : look.Values.Append( look.Cover );

	// The layers there's any of, from the top down, and each one's place in a row.
	IEnumerable<(TerrainLayers.Layer Layer, int At)> Drawn =>
		_layers.Layers.AsEnumerable().Reverse().Select( l => (l, Array.IndexOf( _painted, (byte)l.Index )) ).Where( l => l.Item2 >= 0 );

	public string Function( string name, bool killOnly )
	{
		if ( killOnly ) return null;
		var text = new StringBuilder( "#include \"frostbite/frostbite_terrain.hlsl\"\n" );
		text.Append( $"void {name}( float i[{ScalarProgram.FirstFree}], inout float o[{GBufferProgram.OutCount}] )\n{{\n" );
		text.Append( "\tGroundPlace at = FindGround( i );\n\tGroundLook ground = (GroundLook)0, detail = (GroundLook)0;\n\tfloat rest = 1;\n" );
		foreach ( var (layer, at) in Drawn )
		{
			text.Append( $"\tbool lowest{at};\n\tfloat mask{at} = GroundMask( at, {at}, rest, lowest{at} ), cover{at} = 0;\n" );
			text.Append( $"\t[branch] if ( mask{at} > 0 )\n\t{{\n" );
			var values = Values( text, layer.Far, $"mask{at}" );
			WriteCover( text, values, layer.Far, at, $"cover{at}" );
			WriteLook( text, values, layer.Far, "ground", layer.Smoothness );
			text.Append( "\t}\n" );
		}
		text.Append( "\tground = GroundStored( ground );\n" );

		var near = Drawn.Where( l => l.Layer.Near is not null ).ToList();
		if ( near.Count > 0 )
		{
			float reach = near.Max( l => l.Layer.Reach );
			text.Append( $"\tfloat away = distance( at.World, at.Camera );\n\t[branch] if ( {Within( reach )} )\n\t{{\n\t\trest = 1;\n\t\tfloat left = 0;\n" );
			// Below the last that has a near look the far one is all there is.
			foreach ( var (layer, at) in Drawn.TakeWhile( l => l.Layer.Index >= near[^1].Layer.Index ) )
			{
				string asFar = $"left += cover{at} * rest;\n\t\trest *= 1 - cover{at};\n";
				if ( layer.Near is null )
				{
					text.Append( $"\t\t{asFar}" );
					continue;
				}
				text.Append( $"\t\t[branch] if ( mask{at} > 0 && {Within( layer.Reach )} )\n\t\t{{\n" );
				var values = Values( text, layer.Near, $"mask{at}" );
				WriteCover( text, values, layer.Near, -1, "float cover" );
				WriteLook( text, values, layer.Near, "detail" );
				text.Append( "\t\t}\n" );
				if ( float.IsFinite( layer.Reach ) ) text.Append( $"\t\telse\n\t\t{{\n\t\t{asFar}\t\t}}\n" );
			}
			text.Append( "\t\tLay( detail, left + rest, ground.Albedo, ground.Normal, ground.Smoothness );\n\t\tground = detail;\n\t}\n" );
		}
		text.Append( $"\to[{GBufferProgram.OutAlbedo}] = ground.Albedo.x; o[{GBufferProgram.OutAlbedo + 1}] = ground.Albedo.y; o[{GBufferProgram.OutAlbedo + 2}] = ground.Albedo.z;\n" );
		text.Append( $"\to[{GBufferProgram.OutNormal}] = ground.Normal.x; o[{GBufferProgram.OutNormal + 1}] = ground.Normal.y; o[{GBufferProgram.OutNormal + 2}] = ground.Normal.z;\n" );
		text.Append( $"\to[{GBufferProgram.OutSmoothness}] = saturate( ground.Smoothness );\n}}\n" );
		return text.ToString();
	}

	const string Indent = "\t\t\t";

	static string Within( float reach ) => float.IsFinite( reach ) ? $"away < {HlslValues.Literal( reach )}" : "true";

	// How much the layer covers, and what that leaves for those below it. From afar, one no shader has cover anything shows only where it's the
	// lowest; its near look lets what's below it through itself.
	static void WriteCover( StringBuilder text, HlslValues values, TerrainLayers.Look look, int at, string cover )
	{
		if ( look.Cover >= 0 ) values.Write( new[] { look.Cover }, Indent );
		string own = look.Cover < 0 ? "0" : values.Name( look.Cover );
		text.Append( $"{Indent}{cover} = {(at >= 0 ? $"lowest{at} ? 1 : {own}" : look.Cover < 0 ? "1" : own)};\n" );
		string name = cover[(cover.LastIndexOf( ' ' ) + 1)..];
		text.Append( $"{Indent}float weight = {name} * rest;\n{Indent}rest *= 1 - {name};\n" );
	}

	static void WriteLook( StringBuilder text, HlslValues values, TerrainLayers.Look look, string onto, float? smoothness = null )
	{
		text.Append( $"{Indent}[branch] if ( weight > {HlslValues.Literal( Least )} )\n{Indent}{{\n" );
		values.Write( smoothness is null ? look.Values : look.Values[..6], Indent + "\t" );
		string Three( int first ) => $"float3( {values.Name( look.Values[first] )}, {values.Name( look.Values[first + 1] )}, {values.Name( look.Values[first + 2] )} )";
		text.Append( $"{Indent}\tLay( {onto}, weight, {Three( 0 )}, {Three( 3 )}, {(smoothness is { } given ? HlslValues.Literal( given ) : values.Name( look.Values[6] ))} );\n{Indent}}}\n" );
	}

	HlslValues Values( StringBuilder text, TerrainLayers.Look look, string mask )
	{
		var e = look.Pass.Expressions;
		var slopes = new Dictionary<(int, int), int>();
		return new HlslValues( e, text, Input, Read, _ => false );

		string Input( int register, int channel ) => register switch
		{
			TerrainLayerPass.MaskRegister => mask,
			TerrainLayerPass.WorldRegister => $"at.World.{"xyz"[channel]}",
			TerrainLayerPass.SlopeRegister => $"at.Slope.{"xy"[channel]}",
			TerrainLayerPass.TintRegister => channel < 3 ? $"at.Tint.{"xyz"[channel]}" : "1.0",
			TerrainLayerPass.FarRegister => channel switch
			{
				< 3 => $"sqrt( ground.Albedo.{"xyz"[channel]} )",
				6 => "ground.Smoothness",
				3 or 5 or 7 => $"( ground.Normal.{"xyz"[(channel - 3) / 2]} * 0.5 + 0.5 )",
				_ => "0.0",
			},
			Sm4Expressions.CameraRegister => $"at.Camera.{"xyz"[channel]}",
			Sm4Expressions.TimeRegister => $"i[{ScalarProgram.Time}]",
			_ => "0.0",
		};

		// In a branch a texture can't tell how fast its coordinates change across the screen: they're given it.
		string Read( Sm4Expressions.Node read, Func<int, string> name )
		{
			int slot = Array.IndexOf( Textures, look.Pass.Textures[read.Register] );
			string Across( string screen ) => $"float2( {Along( read.A, screen )}, {Along( read.B, screen )} )";
			return $"ReadGround{(Srgb[slot] ? "Srgb" : "")}( g_vTerrainTextures{slot / 4}.{"xyzw"[slot % 4]}, float2( {name( read.A )}, {name( read.B )} ), {Across( "at.Right" )}, {Across( "at.Down" )} )";
		}
		string Along( int coordinate, string screen )
		{
			var parts = new List<string>();
			for ( int axis = 0; axis < 3; axis++ )
				if ( Slope( coordinate, axis ) is var slope && slope != e.Zero && e.IsConst( slope ) ) parts.Add( $"{HlslValues.Literal( e.Nodes[slope].Value )} * {screen}.{"xyz"[axis]}" );
			return parts.Count == 0 ? "0" : string.Join( " + ", parts );
		}
		// How fast a coordinate changes along an axis of the world. What bends it, a height it's shifted by say, counts as even.
		int Slope( int id, int axis )
		{
			if ( slopes.TryGetValue( (id, axis), out int known ) ) return known;
			var n = e.Nodes[id];
			int Of( int x ) => Slope( x, axis );
			int Product( int a, int b ) => e.Combine( ScalarOp.Add, e.IsConst( a ) ? e.Combine( ScalarOp.Mul, a, Of( b ) ) : e.Zero, e.IsConst( b ) ? e.Combine( ScalarOp.Mul, b, Of( a ) ) : e.Zero );
			return slopes[(id, axis)] = n.Op switch
			{
				ScalarOp.Input => n.Register == TerrainLayerPass.WorldRegister && n.Channel == axis ? e.One : e.Zero,
				ScalarOp.Add => e.Combine( ScalarOp.Add, Of( n.A ), Of( n.B ) ),
				ScalarOp.Neg => e.Combine( ScalarOp.Neg, Of( n.A ) ),
				ScalarOp.Mul => Product( n.A, n.B ),
				ScalarOp.Mad => e.Combine( ScalarOp.Add, Product( n.A, n.B ), Of( n.C ) ),
				_ => e.Zero,
			};
		}
	}

	/// <summary>
	/// The program run on the CPU: the ground's linear albedo, normal and smoothness at a place that far from the camera, with
	/// <paramref name="masks"/> in the order of a map's row. <paramref name="evaluate"/> gives what a look comes to there, its cover first, from
	/// its mask and the far look.
	/// </summary>
	public float[] Run( float[] masks, int lowest, float distance, Func<TerrainLayers.Look, float, float[], float[]> evaluate )
	{
		var ground = RunFar( masks, lowest, evaluate, out var covers );
		if ( !Drawn.Any( l => l.Layer.Near is not null && distance < l.Layer.Reach ) ) return ground;

		var far = new[] { MathF.Sqrt( ground[0] ), MathF.Sqrt( ground[1] ), MathF.Sqrt( ground[2] ), ground[3] * 0.5f + 0.5f, 0, ground[4] * 0.5f + 0.5f, ground[6], ground[5] * 0.5f + 0.5f };
		var near = new float[ground.Length];
		float rest = 1, left = 0;
		foreach ( var (layer, at) in Drawn )
		{
			if ( covers[at] is not { } cover ) continue;
			if ( layer.Near is null || distance >= layer.Reach ) left += cover * rest;
			else
			{
				var look = evaluate( layer.Near, masks[at], far );
				cover = look[0];
				if ( cover * rest > Least ) Lay( near, cover * rest, look.AsSpan( 1 ) );
			}
			rest *= 1 - cover;
		}
		Lay( near, left + rest, ground );
		return near;
	}

	/// <summary>The same of the far looks alone.</summary>
	public float[] RunFar( float[] masks, int lowest, Func<TerrainLayers.Look, float, float[], float[]> evaluate ) => RunFar( masks, lowest, evaluate, out _ );

	// With how far each layer covers those below it, null where it isn't seen.
	float[] RunFar( float[] masks, int lowest, Func<TerrainLayers.Look, float, float[], float[]> evaluate, out float?[] covers )
	{
		var ground = new float[TerrainLayerPass.LookCount];
		covers = new float?[masks.Length];
		float rest = 1;
		foreach ( var (layer, at) in Drawn )
		{
			if ( rest <= Least || masks[at] <= 0 ) continue;
			var look = evaluate( layer.Far, masks[at], null );
			if ( layer.Smoothness is { } given ) look[^1] = given;
			float cover = at == lowest ? 1 : layer.Far.Cover < 0 ? 0 : look[0];
			covers[at] = cover;
			if ( cover * rest > Least ) Lay( ground, cover * rest, look.AsSpan( 1 ) );
			rest *= 1 - cover;
		}
		for ( int k = 0; k < ground.Length; k++ ) ground[k] = Math.Clamp( ground[k], k is < 3 or 6 ? 0 : -1, 1 );
		return ground;
	}

	static void Lay( float[] onto, float weight, ReadOnlySpan<float> look )
	{
		for ( int k = 0; k < onto.Length; k++ ) onto[k] += weight * look[k];
	}
}
