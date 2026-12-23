using System;
using System.Collections.Generic;
using System.Linq;

namespace Frostbite.Dxbc;

/// <summary>
/// Expressions read from a shader laid out as a register program: one float4 an instruction, run in order over a file
/// of scalar registers. It settles what the expressions need (their inputs, the texture slots they read) and runs them
/// on the CPU as the GPU would (<see cref="Run"/>), to check them against the shader; the GPU runs them as HLSL
/// (<see cref="HlslProgram"/>).
/// </summary>
public sealed class ScalarProgram
{
	// The registers the surface fills before the program runs (frostbite_program.hlsl's i[] too).
	public const int Uv0 = 0, Uv1 = 2, World = 4, Color = 7, Tangent = 11, Binormal = 14, Normal = 17, Camera = 20, Time = 23;
	public const int FirstFree = 24, Registers = 4096, MaxSlots = 16, MaxInstructions = 4096;
	// Of the slots, those that can be arrays.
	public const int MaxArrays = 4;

	// Each instruction: x = op + 32 x (1 when its screen derivatives are kept) + 64 x its register; y, z, w its operands'
	// registers. A constant keeps its value in y; a texture read takes u and v from y and z, the texture slot in w
	// (+ 16 x the register of its layer, in an array), and writes rgba to four registers from its own.
	public List<float> Code { get; } = new();
	public int Count => Code.Count / 4;
	// The textures by slot: the shader's texture registers.
	public List<int> Slots { get; } = new();
	// Which of them are arrays.
	public HashSet<int> Arrays { get; } = new();
	// The register each output is in.
	public int[] Outputs { get; private set; }

	/// <summary>
	/// Lays out <paramref name="roots"/>. <paramref name="input"/> names an input's register (by shader register and
	/// component), or null to read it as <paramref name="fallback"/>. Null, with why, when they can't run here.
	/// </summary>
	public static ScalarProgram Build( Sm4Expressions e, IReadOnlyList<int> roots, Func<int, int, int?> input, Func<int, int, float> fallback, out string why )
	{
		why = null;
		var program = new ScalarProgram();
		var nodes = e.Nodes;
		var needed = e.Reach( roots ).OrderBy( x => x ).ToList();
		if ( needed.Any( x => nodes[x].Op == ScalarOp.Unknown ) ) { why = "reads what the surface can't give"; return null; }

		// Texture reads at the same coordinates are one instruction.
		var reads = new Dictionary<(int Register, int U, int V, int Layer), int>();
		var readOf = new Dictionary<int, (int Register, int U, int V, int Layer)>();
		foreach ( var id in needed )
		{
			var n = nodes[id];
			if ( !n.Reads ) continue;
			var key = (n.Register, n.A, n.B, n.C);
			if ( n.Op == ScalarOp.SampleLayer ) program.Arrays.Add( n.Register );
			readOf[id] = key;
			if ( !reads.ContainsKey( key ) ) reads[key] = id;
			if ( !program.Slots.Contains( n.Register ) ) program.Slots.Add( n.Register );
		}
		if ( program.Slots.Count > MaxSlots ) { why = $"{program.Slots.Count} textures"; return null; }
		if ( program.Arrays.Count > MaxArrays ) { why = $"{program.Arrays.Count} texture arrays"; return null; }

		// What texture coordinates are made of keeps its screen derivatives.
		var derivative = e.Reach( reads.Keys.SelectMany( k => new[] { k.U, k.V } ) );

		// Each value's last reader, to free its register after.
		var lastUse = new Dictionary<int, int>();
		int Value( int id ) => readOf.TryGetValue( id, out var k ) ? reads[k] : id;
		foreach ( var id in needed )
		{
			var n = nodes[id];
			int arity = Sm4Expressions.Arity( n.Op );
			if ( arity > 0 ) lastUse[Value( n.A )] = id;
			if ( arity > 1 ) lastUse[Value( n.B )] = id;
			if ( arity > 2 ) lastUse[Value( n.C )] = id;
		}
		foreach ( var r in roots ) lastUse[Value( r )] = int.MaxValue;

		var free = new SortedSet<int>( Enumerable.Range( FirstFree, Registers - FirstFree ) );
		var at = new Dictionary<int, int>();
		int Allocate( int width )
		{
			foreach ( var r in free )
				if ( Enumerable.Range( r, width ).All( free.Contains ) )
				{
					for ( int k = 0; k < width; k++ ) free.Remove( r + k );
					return r;
				}
			return -1;
		}
		void Release( int value, int width )
		{
			if ( !at.TryGetValue( width == 4 ? -1 - value : value, out var r ) || r < FirstFree ) return;
			for ( int k = 0; k < width; k++ ) free.Add( r + k );
		}
		void Emit( ScalarOp op, bool keep, int register, float y, float z, float w )
		{
			program.Code.Add( (int)op + (keep ? 32 : 0) + 64 * register );
			program.Code.Add( y );
			program.Code.Add( z );
			program.Code.Add( w );
		}

		var pending = new List<(int Value, int Width)>();
		foreach ( var id in needed )
		{
			var n = nodes[id];
			int register;
			if ( n.Reads )
			{
				var key = readOf[id];
				int first = reads[key];
				if ( first != id ) { at[id] = at[-1 - first] + n.Channel; continue; }
				register = Allocate( 4 );
				if ( register < 0 ) { why = "too many values at once"; return null; }
				Emit( n.Op, false, register, at[n.A], at[n.B], program.Slots.IndexOf( n.Register ) + (n.Op == ScalarOp.SampleLayer ? MaxSlots * at[n.C] : 0) );
				at[id] = register + n.Channel;
				// The block's base, for freeing.
				at[-1 - id] = register;
			}
			else if ( n.Op == ScalarOp.Input )
			{
				var fixedAt = input( n.Register, n.Channel );
				if ( fixedAt is { } r ) { at[id] = r; continue; }
				register = Allocate( 1 );
				if ( register < 0 ) { why = "too many values at once"; return null; }
				Emit( ScalarOp.Const, false, register, fallback( n.Register, n.Channel ), 0, 0 );
				at[id] = register;
			}
			else if ( n.Op == ScalarOp.Const )
			{
				register = Allocate( 1 );
				if ( register < 0 ) { why = "too many values at once"; return null; }
				Emit( ScalarOp.Const, false, register, n.Value, 0, 0 );
				at[id] = register;
			}
			else
			{
				int arity = Sm4Expressions.Arity( n.Op );
				float a = at[n.A], b = arity > 1 ? at[n.B] : 0, c = arity > 2 ? at[n.C] : 0;
				// Operands that end here free their registers before this one is taken, so it can reuse one.
				foreach ( var (v, w) in Ends( id ) ) Release( v, w );
				register = Allocate( 1 );
				if ( register < 0 ) { why = "too many values at once"; return null; }
				Emit( n.Op, derivative.Contains( id ), register, a, b, c );
				at[id] = register;
				continue;
			}
			foreach ( var (v, w) in Ends( id ) ) Release( v, w );
		}

		IEnumerable<(int, int)> Ends( int id )
		{
			var n = nodes[id];
			int arity = Sm4Expressions.Arity( n.Op );
			var operands = new HashSet<int>();
			if ( arity > 0 ) operands.Add( Value( n.A ) );
			if ( arity > 1 ) operands.Add( Value( n.B ) );
			if ( arity > 2 ) operands.Add( Value( n.C ) );
			foreach ( var v in operands )
				if ( lastUse.GetValueOrDefault( v ) == id )
				{
					bool block = nodes[v].Reads;
					yield return block ? (v, 4) : (v, 1);
				}
		}

		if ( program.Count > MaxInstructions ) { why = $"{program.Count} instructions"; return null; }
		program.Outputs = roots.Select( r => at[r] ).ToArray();
		return program;
	}

	/// <summary>Runs the program as the GPU would, for one pixel: the registers it ends with.</summary>
	public float[] Run( Func<int, float> input, Func<int, float, float, float, float[]> sample )
	{
		var r = new float[Registers];
		for ( int i = 0; i < FirstFree; i++ ) r[i] = input( i );
		for ( int i = 0; i < Count; i++ )
		{
			int x = (int)Code[i * 4];
			var op = (ScalarOp)(x % 32);
			int dst = x / 64;
			float y = Code[i * 4 + 1], z = Code[i * 4 + 2], w = Code[i * 4 + 3];
			switch ( op )
			{
				case ScalarOp.Const: r[dst] = y; break;
				case ScalarOp.Sample:
				case ScalarOp.SampleLayer:
				{
					var t = sample( Slots[(int)w % MaxSlots], r[(int)y], r[(int)z], op == ScalarOp.SampleLayer ? r[(int)w / MaxSlots] : 0 );
					for ( int k = 0; k < 4; k++ ) r[dst + k] = t[k];
					break;
				}
				case ScalarOp.Select: r[dst] = r[(int)y] != 0 ? r[(int)z] : r[(int)w]; break;
				default: r[dst] = Sm4Expressions.Fold( op, r[(int)y], r[(int)z], r[(int)w] ); break;
			}
		}
		return r;
	}
}
