using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Frostbite.Dxbc;

/// <summary>
/// Expressions read from a shader written back out as an HLSL function: one local a value, in the order they're
/// made, so the GPU runs them as straight-line code.
/// </summary>
public static class HlslProgram
{
	/// <summary>
	/// <c>void name( float i[N], inout float o[M] )</c>, which sets <c>o[outputs[k]]</c> to <paramref name="roots"/>[k].
	/// <paramref name="input"/> gives the HLSL for an input (shader register and component); <paramref name="texture"/>
	/// the texture object a texture register is read from, and <paramref name="srgb"/> whether it's decoded from sRGB.
	/// </summary>
	public static string Function( Sm4Expressions e, string name, IReadOnlyList<int> roots, IReadOnlyList<int> outputs,
		Func<int, int, string> input, Func<int, string> texture, Func<int, bool> srgb, string sampler, int inputCount, int outputCount )
	{
		var nodes = e.Nodes;
		var needed = e.Reach( roots ).OrderBy( x => x ).ToList();
		var text = new StringBuilder();
		text.Append( $"void {name}( float i[{inputCount}], inout float o[{outputCount}] )\n{{\n" );
		var reads = new Dictionary<(int Register, int U, int V, int Layer), string>();
		string N( int id ) => $"n{id}";

		foreach ( var id in needed )
		{
			var n = nodes[id];
			string a = N( n.A ), b = N( n.B ), c = N( n.C );
			string value;
			switch ( n.Op )
			{
				case ScalarOp.Const: value = Literal( n.Value ); break;
				case ScalarOp.Input: value = input( n.Register, n.Channel ); break;
				case ScalarOp.Sample:
				case ScalarOp.SampleLayer:
				{
					var key = (n.Register, n.A, n.B, n.C);
					if ( !reads.TryGetValue( key, out var read ) )
					{
						read = reads[key] = $"t{id}";
						text.Append( $"\tfloat4 {read} = {texture( n.Register )}.Sample( {sampler}, {(n.Op == ScalarOp.Sample ? $"float2( {a}, {b} )" : $"float3( {a}, {b}, {c} )")} );\n" );
						if ( srgb( n.Register ) ) text.Append( $"\t{read}.rgb = SrgbToLinearProgram( {read}.rgb );\n" );
					}
					value = $"{read}.{"xyzw"[n.Channel]}";
					break;
				}
				case ScalarOp.Add: value = $"{a} + {b}"; break;
				case ScalarOp.Mul: value = $"{a} * {b}"; break;
				case ScalarOp.Mad: value = $"mad( {a}, {b}, {c} )"; break;
				case ScalarOp.Div: value = $"{a} / {b}"; break;
				case ScalarOp.Min: value = $"min( {a}, {b} )"; break;
				case ScalarOp.Max: value = $"max( {a}, {b} )"; break;
				case ScalarOp.Sqrt: value = $"sqrt( {a} )"; break;
				case ScalarOp.Rsq: value = $"rsqrt( {a} )"; break;
				case ScalarOp.Exp2: value = $"exp2( {a} )"; break;
				case ScalarOp.Log2: value = $"log2( {a} )"; break;
				case ScalarOp.Frac: value = $"frac( {a} )"; break;
				case ScalarOp.Floor: value = $"floor( {a} )"; break;
				case ScalarOp.Ceil: value = $"ceil( {a} )"; break;
				case ScalarOp.Round: value = $"round( {a} )"; break;
				case ScalarOp.Trunc: value = $"trunc( {a} )"; break;
				case ScalarOp.Lt: value = $"( {a} < {b} ? 1.0 : 0.0 )"; break;
				case ScalarOp.Ge: value = $"( {a} >= {b} ? 1.0 : 0.0 )"; break;
				case ScalarOp.Eq: value = $"( {a} == {b} ? 1.0 : 0.0 )"; break;
				case ScalarOp.Ne: value = $"( {a} != {b} ? 1.0 : 0.0 )"; break;
				case ScalarOp.Select: value = $"( {a} != 0 ? {b} : {c} )"; break;
				case ScalarOp.Sin: value = $"sin( {a} )"; break;
				case ScalarOp.Cos: value = $"cos( {a} )"; break;
				case ScalarOp.Sat: value = $"saturate( {a} )"; break;
				case ScalarOp.Abs: value = $"abs( {a} )"; break;
				case ScalarOp.Neg: value = $"-{a}"; break;
				default: throw new InvalidOperationException( $"{n.Op} can't be written out" );
			}
			text.Append( $"\tfloat {N( id )} = {value};\n" );
		}
		for ( int k = 0; k < roots.Count; k++ ) text.Append( $"\to[{outputs[k]}] = {N( roots[k] )};\n" );
		text.Append( "}\n" );
		return text.ToString();
	}

	// Exactly the shader's value, infinities and NaNs too.
	static string Literal( float value ) =>
		float.IsFinite( value ) && !(value == 0 && float.IsNegative( value )) && value == float.Parse( value.ToString( "R", CultureInfo.InvariantCulture ), CultureInfo.InvariantCulture )
			? value.ToString( "R", CultureInfo.InvariantCulture ) + (value.ToString( "R", CultureInfo.InvariantCulture ).Contains( 'E' ) || value.ToString( "R", CultureInfo.InvariantCulture ).Contains( '.' ) ? "" : ".0")
			: $"asfloat( 0x{BitConverter.SingleToUInt32Bits( value ):X8}u )";
}
