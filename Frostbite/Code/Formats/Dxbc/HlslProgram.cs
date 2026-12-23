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
		var text = new StringBuilder();
		text.Append( $"void {name}( float i[{inputCount}], inout float o[{outputCount}] )\n{{\n" );
		var written = new HlslValues( e, text, input, ( read, at ) => $"{texture( read.Register )}.Sample( {sampler}, {(read.Op == ScalarOp.Sample ? $"float2( {at( read.A )}, {at( read.B )} )" : $"float3( {at( read.A )}, {at( read.B )}, {at( read.C )} )")} )", srgb );
		written.Write( roots, "\t" );
		for ( int k = 0; k < roots.Count; k++ ) text.Append( $"\to[{outputs[k]}] = {written.Name( roots[k] )};\n" );
		text.Append( "}\n" );
		return text.ToString();
	}
}

/// <summary>
/// A shader's values as they're written into a block of HLSL, each once: one written is there for whatever follows in its block.
/// <paramref name="read"/> gives the HLSL that reads a texture, from the read and its operands' names.
/// </summary>
public sealed class HlslValues( Sm4Expressions e, StringBuilder text, Func<int, int, string> input, Func<Sm4Expressions.Node, Func<int, string>, string> read, Func<int, bool> srgb )
{
	readonly HashSet<int> _written = new();
	readonly Dictionary<(int Register, int U, int V, int Layer), string> _reads = new();

	public string Name( int id ) => $"n{id}";

	/// <summary>Writes what <paramref name="roots"/> are made of that isn't written yet.</summary>
	public void Write( IEnumerable<int> roots, string indent )
	{
		foreach ( var id in e.Reach( roots ).OrderBy( x => x ) )
		{
			if ( !_written.Add( id ) ) continue;
			var n = e.Nodes[id];
			string a = Name( n.A ), b = Name( n.B ), c = Name( n.C );
			string value;
			switch ( n.Op )
			{
				case ScalarOp.Const: value = Literal( n.Value ); break;
				case ScalarOp.Input: value = input( n.Register, n.Channel ); break;
				case ScalarOp.Sample:
				case ScalarOp.SampleLayer:
				{
					var key = (n.Register, n.A, n.B, n.C);
					if ( !_reads.TryGetValue( key, out var made ) )
					{
						made = _reads[key] = $"t{id}";
						text.Append( $"{indent}float4 {made} = {read( n, Name )};\n" );
						if ( srgb( n.Register ) ) text.Append( $"{indent}{made}.rgb = SrgbToLinearProgram( {made}.rgb );\n" );
					}
					value = $"{made}.{"xyzw"[n.Channel]}";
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
			text.Append( $"{indent}float {Name( id )} = {value};\n" );
		}
	}

	// Exactly the shader's value, infinities and NaNs too.
	public static string Literal( float value ) =>
		float.IsFinite( value ) && !(value == 0 && float.IsNegative( value )) && value == float.Parse( value.ToString( "R", CultureInfo.InvariantCulture ), CultureInfo.InvariantCulture )
			? value.ToString( "R", CultureInfo.InvariantCulture ) + (value.ToString( "R", CultureInfo.InvariantCulture ).Contains( 'E' ) || value.ToString( "R", CultureInfo.InvariantCulture ).Contains( '.' ) ? "" : ".0")
			: $"asfloat( 0x{BitConverter.SingleToUInt32Bits( value ):X8}u )";
}
