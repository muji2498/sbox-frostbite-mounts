using System;
using System.Collections.Generic;
using System.Linq;

namespace Frostbite.Dxbc;

public enum ScalarOp : byte
{
	Const, Input, Unknown, Add, Mul, Mad, Div, Min, Max, Sqrt, Rsq, Exp2, Log2, Frac, Floor, Ceil, Round, Trunc,
	Lt, Ge, Eq, Ne, Select, Sin, Cos, Sample, Sat, Abs, Neg,
	// A read of one of a texture array's: its third operand picks which.
	SampleLayer,
}

/// <summary>
/// A pixel shader as scalar expressions: what each output component is, in terms of its inputs, its constants and its
/// texture reads, with control flow folded into selects and every constant folded. Read by running the shader's code on
/// expressions instead of numbers.
/// </summary>
public sealed class Sm4Expressions
{
	public readonly record struct Node( ScalarOp Op, int A, int B, int C, float Value, int Register, int Channel )
	{
		public bool Reads => Op is ScalarOp.Sample or ScalarOp.SampleLayer;
	}

	// Input registers for the values the shader reads from its constants but the surface supplies.
	public const int CameraRegister = -1, TimeRegister = -2;
	// And for those a reader of its targets takes back out: the sun's direction and colour, and each component of the
	// matrices a normal is turned onto a cube's face by.
	public const int SunRegister = -3, SunColorRegister = -4, FaceRegister = -5;
	// And for what a vertex shader is fed by the engine: its instances' transforms, the camera's and the like.
	public const int EngineRegister = -6;
	// What the shaders call them.
	public const string CameraName = "cameraPos", TimeName = "time", SunName = "sunDirection", SunColorName = "sunColor", FacesName = "cubeFaces", OlderFacesName = "normalBasisTransforms";
	// The sun's, in shaders that have the second of these; those without it know the direction by the same name, and don't read it back.
	public const string OlderSunName = "outdoorLightDir", OlderSunColorName = "outdoorLightIlluminanceAndSpecularScale";

	const float Far = 1e6f;

	public List<Node> Nodes { get; } = new();
	// Each output register's four components (node ids).
	public int[][] Outputs { get; private init; } = new int[8][];
	// 1 where the pixel is discarded, else 0.
	public int Kill { get; private set; }
	public Sm4Shader Shader { get; private set; }
	public string Failure { get; private set; }

	readonly Dictionary<Node, int> _ids = new();
	// Nodes holding a comparison's result as 1 or 0 (the shader's all-ones or zero).
	readonly HashSet<int> _masks = new();
	int _steps;
	Func<int, bool> _given;
	SurfaceInputs _inputs;

	public int Zero { get; private set; }
	public int One { get; private set; }

	/// <summary>
	/// Reads a pixel shader. <paramref name="constant"/> gives a constant buffer variable's value (null: 0), or names it
	/// as the camera's position or the time by returning null and setting <paramref name="register"/>. What's read from
	/// registers <paramref name="given"/> isn't true of is zero, and its inputs are what
	/// <paramref name="inputs"/> knows of them.
	/// </summary>
	public static Sm4Expressions Read( Sm4Shader shader, Func<string, float[]> constant, Func<int, bool> given = null, SurfaceInputs inputs = null )
	{
		var e = new Sm4Expressions { Shader = shader, _given = given, _inputs = inputs };
		e.Zero = e.Const( 0f );
		e.One = e.Const( 1f );
		e.Kill = e.Zero;
		for ( int i = 0; i < e.Outputs.Length; i++ ) e.Outputs[i] = new[] { e.Zero, e.Zero, e.Zero, e.Zero };
		try
		{
			var state = new State( e, shader, constant );
			e.Block( state, 0, shader.Instructions.Count, out _ );
			for ( int i = 0; i < e.Outputs.Length; i++ ) e.Outputs[i] = state.Outputs[i];
			e.Kill = state.Kill;
		}
		catch ( Unsupported u ) { e.Failure = u.Message; }
		return e;
	}

	// A vertex shader can fill this many registers.
	const int VertexOutputs = 32;

	// In a vertex shader, what the engine feeds it: one input for each place it's read from.
	Dictionary<object, int> _engine;
	Sm4Instruction _running;

	/// <summary>
	/// Reads a vertex shader. What isn't its vertex's own stands as inputs of <see cref="EngineRegister"/>, so outputs
	/// are the same expression where they're made the same way.
	/// </summary>
	public static Sm4Expressions ReadVertex( Sm4Shader shader )
	{
		var e = new Sm4Expressions { Shader = shader, Outputs = new int[VertexOutputs][], _engine = new() };
		e.Zero = e.Const( 0f );
		e.One = e.Const( 1f );
		e.Kill = e.Zero;
		var state = new State( e, shader, _ => null );
		try { e.Block( state, 0, shader.Instructions.Count, out _ ); }
		catch ( Unsupported u ) { e.Failure = u.Message; }
		for ( int i = 0; i < e.Outputs.Length; i++ ) e.Outputs[i] = state.Outputs[i];
		if ( e.Failure is null ) e.Shown();
		return e;
	}

	// One that can leave its object undrawn, every output zero, reads as where it's drawn.
	void Shown()
	{
		if ( Shader.Outputs.FirstOrDefault( o => o.Name == "SV_Position" ) is not { } position || Nodes[Outputs[position.Register][3]] is not { Op: ScalarOp.Select } hidden ) return;
		bool otherwise = hidden.C == Zero;
		if ( !otherwise && hidden.B != Zero ) return;
		foreach ( var output in Outputs )
			for ( int i = 0; i < 4; i++ )
				output[i] = Replace( output[i], id => Nodes[id] is { Op: ScalarOp.Select } n && n.A == hidden.A ? otherwise ? n.B : n.C : null );
	}

	/// <summary>In a vertex shader, whether a node is made from one of the engine's constants.</summary>
	public bool ReadsConstant( int node, string name )
	{
		if ( _engine is null || Shader.Variables.Where( v => v.Name == name ).Select( v => ((int Slot, int Offset, int Size)?)(v.Slot, v.Offset, v.Size) ).FirstOrDefault() is not { } constant ) return false;
		return Reach( new[] { node } ).Select( x => Nodes[x] ).Any( n => n is { Op: ScalarOp.Input, Register: EngineRegister }
			&& _engine.First( e => e.Value == n.Channel / 4 ).Key is ValueTuple<int, int, int> place && place.Item1 == constant.Slot
			&& (place.Item2 * 4 + n.Channel % 4) * sizeof( float ) is var at && at >= constant.Offset && at < constant.Offset + constant.Size );
	}

	int Engine( object place, int component )
	{
		if ( !_engine.TryGetValue( place, out int index ) ) _engine[place] = index = _engine.Count;
		return Input( EngineRegister, index * 4 + component );
	}

	sealed class Unsupported : Exception { public Unsupported( string why ) : base( why ) { } }

	sealed class State
	{
		public int[][] Temps;
		public Dictionary<int, int[][]> Indexable = new();
		public int[][] Outputs;
		public int Kill;
		public Dictionary<int, int[]> Constants = new();
		public bool Returned;
		// In a loop, the states of the pixels that have left it and the tests they left on.
		public List<(int Test, State State)> Left;
		// Where the cube faces' matrices lie, in registers.
		public (int Slot, int From, int Count) Faces = (-1, 0, 0);

		public State( Sm4Expressions e, Sm4Shader shader, Func<string, float[]> constant )
		{
			Temps = new int[Math.Max( 1, shader.TempCount )][];
			for ( int i = 0; i < Temps.Length; i++ ) Temps[i] = new[] { e.Zero, e.Zero, e.Zero, e.Zero };
			foreach ( var (reg, size) in shader.IndexableTemps )
			{
				var x = new int[Math.Max( 1, size )][];
				for ( int i = 0; i < x.Length; i++ ) x[i] = new[] { e.Zero, e.Zero, e.Zero, e.Zero };
				Indexable[reg] = x;
			}
			Outputs = new int[e.Outputs.Length][];
			for ( int i = 0; i < Outputs.Length; i++ ) Outputs[i] = new[] { e.Zero, e.Zero, e.Zero, e.Zero };
			Kill = e.Zero;

			var sizes = new Dictionary<int, int>();
			foreach ( var v in shader.Variables ) if ( v.Slot >= 0 ) sizes[v.Slot] = Math.Max( sizes.GetValueOrDefault( v.Slot ), v.Offset + v.Size );
			foreach ( var (slot, size) in sizes ) Constants[slot] = Enumerable.Repeat( e.Zero, (size + 15) / 16 * 4 ).ToArray();
			bool olderSun = shader.Variables.Any( v => v.Name == OlderSunColorName );
			foreach ( var v in shader.Variables )
			{
				if ( v.Slot < 0 ) continue;
				var cb = Constants[v.Slot];
				int at = v.Offset / 4;
				if ( v.Name == CameraName )
				{
					for ( int k = 0; k < 3 && at + k < cb.Length; k++ ) cb[at + k] = e.Input( CameraRegister, k );
					continue;
				}
				if ( v.Name is SunName or SunColorName || olderSun && v.Name is OlderSunName or OlderSunColorName )
				{
					for ( int k = 0; k < 3 && at + k < cb.Length; k++ ) cb[at + k] = e.Input( v.Name is SunName or OlderSunName ? SunRegister : SunColorRegister, k );
					continue;
				}
				if ( v.Name is FacesName or OlderFacesName )
				{
					Faces = (v.Slot, v.Offset / 16, v.Size / 16);
					continue;
				}
				if ( v.Name == TimeName )
				{
					// Some games keep it as a vector, each part its own clock: all run as the one.
					for ( int k = 0; k < Math.Max( 1, v.Size / 4 ) && at + k < cb.Length; k++ ) cb[at + k] = e.Input( TimeRegister, 0 );
					continue;
				}
				var value = constant( v.Name );
				if ( value is null ) continue;
				for ( int k = 0; k < Math.Min( value.Length, v.Size / 4 ); k++ ) if ( at + k < cb.Length ) cb[at + k] = e.Const( value[k] );
			}
		}

		State() { }

		public void Become( State other ) => (Temps, Outputs, Indexable, Kill) = (other.Temps, other.Outputs, other.Indexable, other.Kill);

		public State Clone()
		{
			var s = new State
			{
				Temps = Temps.Select( t => t.ToArray() ).ToArray(),
				Outputs = Outputs.Select( t => t.ToArray() ).ToArray(),
				Indexable = Indexable.ToDictionary( x => x.Key, x => x.Value.Select( t => t.ToArray() ).ToArray() ),
				Kill = Kill,
				Constants = Constants,
				Returned = Returned,
				Faces = Faces,
			};
			return s;
		}
	}

	// Runs instructions [from, to); false in `broke` when a loop's break was taken.
	void Block( State s, int from, int to, out bool broke )
	{
		broke = false;
		var list = Shader.Instructions;
		int pc = from;
		while ( pc < to )
		{
			if ( ++_steps > 100000 ) throw new Unsupported( "too long" );
			var ins = list[pc];
			var ops = ins.Operands;
			switch ( ins.Op )
			{
				case Sm4Op.Ret: s.Returned = true; return;
				case Sm4Op.RetC:
				{
					int c = Test( s, ins, ops[0] );
					if ( c == Zero ) break;
					if ( c == One ) { s.Returned = true; return; }
					throw new Unsupported( "conditional return" );
				}
				case Sm4Op.Discard:
				{
					int c = Test( s, ins, ops[0] );
					s.Kill = Max( s.Kill, c );
					break;
				}
				case Sm4Op.If:
				{
					int elseAt = ins.Jump, endAt = list[elseAt].Op == Sm4Op.Else ? list[elseAt].Jump : elseAt;
					int c = Test( s, ins, ops[0] );
					if ( c == One || c == Zero )
					{
						if ( c == One ) Block( s, pc + 1, elseAt, out broke );
						else if ( elseAt != endAt ) Block( s, elseAt + 1, endAt, out broke );
						if ( broke || s.Returned ) return;
					}
					else
					{
						var then = s.Clone();
						Block( then, pc + 1, elseAt, out bool b1 );
						var other = s.Clone();
						if ( elseAt != endAt ) Block( other, elseAt + 1, endAt, out bool b2 );
						if ( then.Returned || other.Returned ) throw new Unsupported( "branch leaves early" );
						if ( b1 )
						{
							// Out of the loop for the pixels that take it; the rest go on round.
							if ( s.Left is null ) throw new Unsupported( "branch leaves early" );
							s.Left.Add( (c, then) );
							s.Become( other );
						}
						else Merge( s, c, then, other );
					}
					pc = endAt + 1;
					continue;
				}
				case Sm4Op.Loop:
				{
					int endAt = ins.Jump;
					var outer = s.Left;
					s.Left = new();
					for ( int n = 0; ; n++ )
					{
						if ( n > 256 || s.Left.Count > MostExits ) throw new Unsupported( "unbounded loop" );
						Block( s, pc + 1, endAt, out bool leave );
						if ( s.Returned ) return;
						if ( leave ) break;
					}
					// Each way out, the last first, over where going on led.
					for ( int n = s.Left.Count - 1; n >= 0; n-- ) Merge( s, s.Left[n].Test, s.Left[n].State, s.Clone() );
					s.Left = outer;
					pc = endAt + 1;
					continue;
				}
				case Sm4Op.Break: broke = true; return;
				case Sm4Op.BreakC:
				{
					int c = Test( s, ins, ops[0] );
					if ( c == One ) { broke = true; return; }
					if ( c != Zero ) throw new Unsupported( "loop breaks on a varying value" );
					break;
				}
				case Sm4Op.Continue: case Sm4Op.ContinueC: throw new Unsupported( "continue" );
				case Sm4Op.Switch:
				{
					int value = Read( s, ops[0] )[0];
					if ( Nodes[value].Op != ScalarOp.Const ) throw new Unsupported( "switch on a varying value" );
					uint bits = Bits( Nodes[value].Value );
					int depth = 0, target = -1, fallback = -1;
					for ( int j = pc + 1; j < ins.Jump; j++ )
					{
						var o = list[j].Op;
						if ( o is Sm4Op.Switch ) depth++;
						else if ( o is Sm4Op.EndSwitch ) depth--;
						else if ( depth == 0 && o == Sm4Op.Case && list[j].Operands[0].Immediate[0] == bits ) { target = j; break; }
						else if ( depth == 0 && o == Sm4Op.Default && fallback < 0 ) fallback = j;
					}
					int start = target >= 0 ? target : fallback;
					if ( start >= 0 )
					{
						Block( s, start + 1, ins.Jump, out bool left );
						if ( s.Returned ) return;
					}
					pc = ins.Jump + 1;
					continue;
				}
				case Sm4Op.Else: case Sm4Op.EndIf: case Sm4Op.EndLoop: case Sm4Op.Case: case Sm4Op.Default: case Sm4Op.EndSwitch:
				case Sm4Op.Nop: case Sm4Op.Label:
					break;
				case Sm4Op.Call: case Sm4Op.CallC: case Sm4Op.Emit: case Sm4Op.Cut: case Sm4Op.EmitThenCut: throw new Unsupported( ins.Op.ToString() );
				default: Execute( s, ins, ops ); break;
			}
			pc++;
		}
	}

	const int MostExits = 64;

	void Merge( State s, int c, State then, State other )
	{
		for ( int i = 0; i < s.Temps.Length; i++ ) for ( int k = 0; k < 4; k++ ) s.Temps[i][k] = Select( c, then.Temps[i][k], other.Temps[i][k] );
		for ( int i = 0; i < s.Outputs.Length; i++ ) for ( int k = 0; k < 4; k++ ) s.Outputs[i][k] = Select( c, then.Outputs[i][k], other.Outputs[i][k] );
		foreach ( var (reg, x) in s.Indexable )
			for ( int i = 0; i < x.Length; i++ ) for ( int k = 0; k < 4; k++ ) x[i][k] = Select( c, then.Indexable[reg][i][k], other.Indexable[reg][i][k] );
		s.Kill = Select( c, then.Kill, other.Kill );
	}

	// The condition as 1 (taken) or 0, or a node that's either.
	int Test( State s, Sm4Instruction ins, Sm4Operand op )
	{
		int v = Read( s, op )[0];
		var n = Nodes[v];
		if ( n.Op == ScalarOp.Const ) return (Bits( n.Value ) != 0) == ins.NonZero ? One : Zero;
		if ( n.Op == ScalarOp.Unknown ) throw new Unsupported( "branch on an unknown value" );
		int nonZero = _masks.Contains( v ) ? v : Make( ScalarOp.Ne, v, Zero );
		return ins.NonZero ? nonZero : Select( nonZero, Zero, One );
	}

	void Execute( State s, Sm4Instruction ins, Sm4Operand[] ops )
	{
		_running = ins;
		var r = new int[4];
		switch ( ins.Op )
		{
			case Sm4Op.Sample: case Sm4Op.SampleL: case Sm4Op.SampleB: case Sm4Op.SampleD: case Sm4Op.Gather4:
			{
				var c = Read( s, ops[1] );
				var res = ops[2];
				int register = res.Index[0].Offset;
				bool given = _given?.Invoke( register ) != false;
				// Read at the pixel's own place, it's how far what's behind lies: nothing near.
				bool behind = !given && IsConst( c[0] ) && IsConst( c[1] );
				for ( int i = 0; i < 4; i++ ) r[i] = !given ? (behind && res.Swizzle[i] == 0 ? Const( Far ) : Zero) : Sample( register, c[0], c[1], Shader.Arrays.Contains( register ) ? c[2] : null, res.Swizzle[i], Shader.Cubes.Contains( register ) ? c[2] : 0 );
				Write( s, ops[0], r, ins.Saturate );
				return;
			}
			case Sm4Op.SampleC: case Sm4Op.SampleCLz: case Sm4Op.Ld: case Sm4Op.LdMs: case Sm4Op.ResInfo: case Sm4Op.Lod:
			case Sm4Op.SampleInfo: case Sm4Op.SamplePos: case Sm4Op.BufInfo: case Sm4Op.LdRaw: case Sm4Op.LdStructured: case Sm4Op.LdUavTyped:
			case Sm4Op.Gather4C: case Sm4Op.Gather4Po: case Sm4Op.Gather4PoC:
				var from = ops.FirstOrDefault( o => o.Type == Sm4OperandType.Resource );
				bool absent = from is not null && _given?.Invoke( from.Index[0].Offset ) == false;
				for ( int i = 0; i < 4; i++ ) r[i] = absent ? Zero : Unknown();
				Write( s, ops[0], r, false );
				return;
			case Sm4Op.DerivRtx: case Sm4Op.DerivRty: case Sm4Op.DerivRtxCoarse: case Sm4Op.DerivRtxFine: case Sm4Op.DerivRtyCoarse: case Sm4Op.DerivRtyFine:
				for ( int i = 0; i < 4; i++ ) r[i] = Zero;
				Write( s, ops[0], r, false );
				return;
			case Sm4Op.SinCos:
			{
				var a = Read( s, ops[2] );
				if ( ops[0].Type != Sm4OperandType.Null ) Write( s, ops[0], a.Select( x => Make( ScalarOp.Sin, x ) ).ToArray(), ins.Saturate );
				if ( ops[1].Type != Sm4OperandType.Null ) Write( s, ops[1], a.Select( x => Make( ScalarOp.Cos, x ) ).ToArray(), ins.Saturate );
				return;
			}
			case Sm4Op.Dp2: case Sm4Op.Dp3: case Sm4Op.Dp4:
			{
				var a = Read( s, ops[1] ); var b = Read( s, ops[2] );
				int n = ins.Op == Sm4Op.Dp2 ? 2 : ins.Op == Sm4Op.Dp3 ? 3 : 4;
				int d = Mul( a[0], b[0] );
				for ( int i = 1; i < n; i++ ) d = Mad( a[i], b[i], d );
				Write( s, ops[0], new[] { d, d, d, d }, ins.Saturate );
				return;
			}
			case Sm4Op.UDiv: case Sm4Op.IMul: case Sm4Op.UMul:
			{
				var a = Read( s, ops[2], true ); var b = Read( s, ops[3], true );
				var lo = new int[4]; var hi = new int[4];
				for ( int i = 0; i < 4; i++ )
				{
					if ( !IsConst( a[i] ) || !IsConst( b[i] ) ) { lo[i] = hi[i] = Unknown(); continue; }
					uint x = Bits( Nodes[a[i]].Value ), y = Bits( Nodes[b[i]].Value );
					if ( ins.Op == Sm4Op.UDiv ) { hi[i] = Raw( y == 0 ? uint.MaxValue : x / y ); lo[i] = Raw( y == 0 ? uint.MaxValue : x % y ); }
					else if ( ins.Op == Sm4Op.IMul ) { long p = (long)(int)x * (int)y; lo[i] = Raw( (uint)p ); hi[i] = Raw( (uint)(p >> 32) ); }
					else { ulong p = (ulong)x * y; lo[i] = Raw( (uint)p ); hi[i] = Raw( (uint)(p >> 32) ); }
				}
				// udiv writes the quotient first; the multiplies write the high half first.
				if ( ops[0].Type != Sm4OperandType.Null ) Write( s, ops[0], hi, false );
				if ( ops[1].Type != Sm4OperandType.Null ) Write( s, ops[1], lo, false );
				return;
			}
		}

		bool integer = IsInteger( ins.Op );
		var s0 = ops.Length > 1 ? Read( s, ops[1], integer ) : null;
		var s1 = ops.Length > 2 ? Read( s, ops[2], integer ) : null;
		var s2 = ops.Length > 3 ? Read( s, ops[3], integer ) : null;
		for ( int i = 0; i < 4; i++ )
		{
			if ( (ops[0].Mask & (1 << i)) == 0 ) { r[i] = Zero; continue; }
			int a = s0?[i] ?? Zero, b = s1?[i] ?? Zero, c = s2?[i] ?? Zero;
			r[i] = ins.Op switch
			{
				Sm4Op.Add => Add( a, b ),
				Sm4Op.Mul => Mul( a, b ),
				Sm4Op.Mad => Mad( a, b, c ),
				Sm4Op.Div => Make( ScalarOp.Div, a, b ),
				Sm4Op.Min => Make( ScalarOp.Min, a, b ),
				Sm4Op.Max => Max( a, b ),
				Sm4Op.Mov => a,
				Sm4Op.MovC => MovC( a, b, c ),
				Sm4Op.Rsq => Make( ScalarOp.Rsq, a ),
				Sm4Op.Rcp => Make( ScalarOp.Div, One, a ),
				Sm4Op.Sqrt => Make( ScalarOp.Sqrt, a ),
				Sm4Op.Exp => Make( ScalarOp.Exp2, a ),
				Sm4Op.Log => Make( ScalarOp.Log2, a ),
				Sm4Op.Frc => Make( ScalarOp.Frac, a ),
				Sm4Op.RoundNe => Make( ScalarOp.Round, a ),
				Sm4Op.RoundNi => Make( ScalarOp.Floor, a ),
				Sm4Op.RoundPi => Make( ScalarOp.Ceil, a ),
				Sm4Op.RoundZ => Make( ScalarOp.Trunc, a ),
				Sm4Op.Eq => Compare( ScalarOp.Eq, a, b ),
				Sm4Op.Ne => Compare( ScalarOp.Ne, a, b ),
				Sm4Op.Lt => Compare( ScalarOp.Lt, a, b ),
				Sm4Op.Ge => Compare( ScalarOp.Ge, a, b ),
				Sm4Op.FtoI or Sm4Op.FtoU => IsConst( a ) ? Raw( ins.Op == Sm4Op.FtoI ? (uint)(int)Math.Clamp( Nodes[a].Value, int.MinValue, int.MaxValue ) : (uint)Math.Clamp( Nodes[a].Value, 0, uint.MaxValue ) ) : IntOf( a, ins.Op == Sm4Op.FtoU ),
				Sm4Op.ItoF or Sm4Op.UtoF => IsConst( a ) ? Const( ins.Op == Sm4Op.ItoF ? (int)Bits( Nodes[a].Value ) : (float)Bits( Nodes[a].Value ) ) : FloatOf( a ),
				Sm4Op.And => And( a, b ),
				Sm4Op.Or => Or( a, b ),
				Sm4Op.Not => IsConst( a ) ? Raw( ~Bits( Nodes[a].Value ) ) : _masks.Contains( a ) ? Select( a, Zero, One, mask: true ) : Unknown(),
				_ => Integer( ins.Op, a, b, c ),
			};
		}
		Write( s, ops[0], r, ins.Saturate && !integer );
	}

	// A float made an integer and back is the float truncated: the only integer maths kept on varying values.
	readonly Dictionary<int, (int Of, bool Unsigned)> _ints = new();

	int IntOf( int a, bool unsigned )
	{
		int id = Make( ScalarOp.Trunc, unsigned ? Max( a, Zero ) : a );
		int tagged = Nodes.Count;
		Nodes.Add( new Node( ScalarOp.Unknown, id, 0, 0, 0, 0, 0 ) );
		_ints[tagged] = (id, unsigned);
		return tagged;
	}

	int FloatOf( int a ) => WholeOf( a ) ?? Unknown();

	/// <summary>A varying integer as a float: one made from a float, or a comparison's result, -1 where it's true. Null for any other.</summary>
	public int? WholeOf( int a ) => _ints.TryGetValue( a, out var x ) ? x.Of : _masks.Contains( a ) ? Make( ScalarOp.Neg, a ) : IsConst( a ) ? Const( (int)Bits( Nodes[a].Value ) ) : null;

	bool IsUnsigned( int a ) => _ints.TryGetValue( a, out var x ) ? x.Unsigned : IsConst( a ) && (int)Bits( Nodes[a].Value ) >= 0;

	int Whole( int value )
	{
		int tagged = Nodes.Count;
		Nodes.Add( new Node( ScalarOp.Unknown, value, 0, 0, 0, 0, 0 ) );
		_ints[tagged] = (value, false);
		return tagged;
	}

	int Integer( Sm4Op op, int a, int b, int c )
	{
		if ( !IsConst( a ) || !IsConst( b ) || !IsConst( c ) )
		{
			if ( WholeOf( a ) is not { } left || WholeOf( b ) is not { } right ) return Unknown();
			return op switch
			{
				Sm4Op.IAdd => Whole( Add( left, right ) ),
				Sm4Op.IMad when WholeOf( c ) is { } added => Whole( Make( ScalarOp.Mad, left, right, added ) ),
				Sm4Op.UMin when IsUnsigned( a ) && IsUnsigned( b ) => IntOf( Make( ScalarOp.Min, left, right ), true ),
				_ => Unknown(),
			};
		}
		uint x = Bits( Nodes[a].Value ), y = Bits( Nodes[b].Value ), z = Bits( Nodes[c].Value );
		uint v = op switch
		{
			Sm4Op.Xor => x ^ y,
			Sm4Op.IAdd => x + y,
			Sm4Op.IMad => (uint)((int)x * (int)y + (int)z),
			Sm4Op.UMad => x * y + z,
			Sm4Op.IMax => (uint)Math.Max( (int)x, (int)y ),
			Sm4Op.IMin => (uint)Math.Min( (int)x, (int)y ),
			Sm4Op.UMax => Math.Max( x, y ),
			Sm4Op.UMin => Math.Min( x, y ),
			Sm4Op.INeg => (uint)-(int)x,
			Sm4Op.IShl => x << (int)(y & 31),
			Sm4Op.IShr => (uint)((int)x >> (int)(y & 31)),
			Sm4Op.UShr => x >> (int)(y & 31),
			Sm4Op.IEq => x == y ? uint.MaxValue : 0,
			Sm4Op.INe => x != y ? uint.MaxValue : 0,
			Sm4Op.ILt => (int)x < (int)y ? uint.MaxValue : 0,
			Sm4Op.IGe => (int)x >= (int)y ? uint.MaxValue : 0,
			Sm4Op.ULt => x < y ? uint.MaxValue : 0,
			Sm4Op.UGe => x >= y ? uint.MaxValue : 0,
			_ => throw new Unsupported( op.ToString() ),
		};
		return Raw( v );
	}

	static bool IsInteger( Sm4Op op ) => op is Sm4Op.And or Sm4Op.Or or Sm4Op.Xor or Sm4Op.Not or Sm4Op.IAdd or Sm4Op.IMad or Sm4Op.UMad
		or Sm4Op.IMax or Sm4Op.IMin or Sm4Op.UMax or Sm4Op.UMin or Sm4Op.INeg or Sm4Op.IShl or Sm4Op.IShr or Sm4Op.UShr or Sm4Op.IEq
		or Sm4Op.INe or Sm4Op.ILt or Sm4Op.IGe or Sm4Op.ULt or Sm4Op.UGe or Sm4Op.ItoF or Sm4Op.UtoF;

	// x & y: a mask keeps or clears the other value; two masks are both true.
	int And( int a, int b )
	{
		if ( IsConst( a ) && IsConst( b ) ) return Raw( Bits( Nodes[a].Value ) & Bits( Nodes[b].Value ) );
		if ( _masks.Contains( b ) && !_masks.Contains( a ) ) (a, b) = (b, a);
		if ( !_masks.Contains( a ) ) return Unknown();
		if ( _masks.Contains( b ) ) return Select( a, b, Zero, mask: true );
		if ( IsConst( b ) && Bits( Nodes[b].Value ) == uint.MaxValue ) return a;
		return Select( a, b, Zero );
	}

	int Or( int a, int b )
	{
		if ( IsConst( a ) && IsConst( b ) ) return Raw( Bits( Nodes[a].Value ) | Bits( Nodes[b].Value ) );
		if ( IsConst( a ) && Bits( Nodes[a].Value ) == 0 ) return b;
		if ( IsConst( b ) && Bits( Nodes[b].Value ) == 0 ) return a;
		if ( _masks.Contains( a ) && _masks.Contains( b ) ) return Select( a, One, b, mask: true );
		return Unknown();
	}

	int MovC( int c, int a, int b )
	{
		if ( IsConst( c ) ) return Bits( Nodes[c].Value ) != 0 ? a : b;
		if ( Nodes[c].Op == ScalarOp.Unknown ) return Unknown();
		int test = _masks.Contains( c ) ? c : Make( ScalarOp.Ne, c, Zero );
		_masks.Add( test );
		return Select( test, a, b, mask: _masks.Contains( a ) && _masks.Contains( b ) );
	}

	int Compare( ScalarOp op, int a, int b )
	{
		if ( IsConst( a ) && IsConst( b ) )
		{
			float x = Nodes[a].Value, y = Nodes[b].Value;
			bool t = op switch { ScalarOp.Eq => x == y, ScalarOp.Ne => x != y, ScalarOp.Lt => x < y, _ => x >= y };
			return Raw( t ? uint.MaxValue : 0 );
		}
		int id = Make( op, a, b );
		_masks.Add( id );
		return id;
	}

	int[] Read( State s, Sm4Operand op, bool raw = false )
	{
		int[] v;
		switch ( op.Type )
		{
			case Sm4OperandType.Immediate32:
				v = op.Immediate.Length == 1 ? new[] { Raw( op.Immediate[0] ), 0, 0, 0 } : op.Immediate.Select( Raw ).ToArray();
				break;
			case Sm4OperandType.Temp: v = s.Temps[Math.Min( op.Index[0].Offset, s.Temps.Length - 1 )]; break;
			case Sm4OperandType.Input:
			{
				int reg = IndexOf( s, op.Index[0] );
				v = new[] { InputOf( reg, 0 ), InputOf( reg, 1 ), InputOf( reg, 2 ), InputOf( reg, 3 ) };
				break;
			}
			case Sm4OperandType.Output: v = s.Outputs[Math.Clamp( op.Index[0].Offset, 0, s.Outputs.Length - 1 )]; break;
			case Sm4OperandType.IndexableTemp:
			{
				if ( !s.Indexable.TryGetValue( op.Index[0].Offset, out var x ) ) throw new Unsupported( "indexable temp" );
				v = x[Math.Clamp( IndexOf( s, op.Index[1] ), 0, x.Length - 1 )];
				break;
			}
			case Sm4OperandType.ConstantBuffer:
			{
				v = new int[4];
				if ( _engine is not null )
				{
					var place = (op.Index[0].Offset, op.Index[1].Offset, op.Index[1].Relative is { } relative ? Read( s, relative )[0] : -1);
					for ( int i = 0; i < 4; i++ ) v[i] = Engine( place, i );
					break;
				}
				int offset = op.Index[1].Offset - s.Faces.From;
				// A face picked by what's already drawn: the one there stands for whichever it is.
				if ( op.Index[0].Offset == s.Faces.Slot && op.Index[1].Relative is not null && offset >= 0 && offset < 3 )
				{
					for ( int i = 0; i < 4; i++ ) v[i] = Input( FaceRegister, offset * 4 + i );
					break;
				}
				if ( op.Index[1].Relative is { } by && s.Constants.TryGetValue( op.Index[0].Offset, out var table ) && Number( Read( s, by )[0] ) is { } row )
				{
					// One of a table's rows, picked by the pixel.
					int from = op.Index[1].Offset, rows = Math.Min( table.Length / 4 - from, MostRows );
					for ( int i = 0; i < 4; i++ )
					{
						v[i] = Zero;
						for ( int k = rows - 1; k >= 0; k-- ) v[i] = Select( Make( ScalarOp.Eq, row, Const( k ) ), table[(from + k) * 4 + i], v[i] );
					}
					break;
				}
				int e = IndexOf( s, op.Index[1] );
				if ( s.Constants.TryGetValue( op.Index[0].Offset, out var cb ) )
					for ( int i = 0; i < 4; i++ ) v[i] = e >= 0 && e * 4 + i < cb.Length ? cb[e * 4 + i] : Zero;
				else for ( int i = 0; i < 4; i++ ) v[i] = Zero;
				break;
			}
			case Sm4OperandType.ImmediateConstantBuffer:
			{
				int e = IndexOf( s, op.Index[0] );
				var icb = Shader.ImmediateConstants;
				v = new int[4];
				for ( int i = 0; i < 4; i++ ) v[i] = e >= 0 && e * 4 + i < icb.Length ? Raw( icb[e * 4 + i] ) : Zero;
				break;
			}
			default: v = new[] { Unknown(), Unknown(), Unknown(), Unknown() }; break;
		}
		var w = new int[4];
		for ( int i = 0; i < 4; i++ ) w[i] = v[op.Swizzle[i]];
		if ( op.Modifier != 0 )
			for ( int i = 0; i < 4; i++ )
			{
				if ( raw )
				{
					// An integer's negation and magnitude.
					if ( !IsConst( w[i] ) )
					{
						if ( WholeOf( w[i] ) is not { } whole ) { w[i] = Unknown(); continue; }
						if ( (op.Modifier & 2) != 0 ) whole = Make( ScalarOp.Abs, whole );
						if ( (op.Modifier & 1) != 0 ) whole = Make( ScalarOp.Neg, whole );
						w[i] = Whole( whole );
						continue;
					}
					int bits = (int)Bits( Nodes[w[i]].Value );
					if ( (op.Modifier & 2) != 0 ) bits = Math.Abs( bits );
					if ( (op.Modifier & 1) != 0 ) bits = -bits;
					w[i] = Raw( (uint)bits );
					continue;
				}
				if ( (op.Modifier & 2) != 0 ) w[i] = Make( ScalarOp.Abs, w[i] );
				if ( (op.Modifier & 1) != 0 ) w[i] = Make( ScalarOp.Neg, w[i] );
			}
		return w;
	}

	// The shader's inputs by register; system values other than the position read as 0, a front face as true.
	int InputOf( int register, int component )
	{
		var sig = Shader.Inputs.FirstOrDefault( i => i.Register == register && (i.Mask & (1 << component)) != 0 ) ?? Shader.Inputs.FirstOrDefault( i => i.Register == register );
		if ( sig is { SystemValue: 9 } ) return Raw( uint.MaxValue );
		if ( sig is { SystemValue: not 0 } ) return Zero;
		if ( _inputs?.Still( register, component ) is { } still ) return Const( still );
		int input = Input( register, component );
		return _inputs?.Turned( register, component ) == true ? Make( ScalarOp.Neg, input ) : input;
	}

	const int MostRows = 32;

	// A varying integer as the float it was made from; null when it's constant or not one.
	int? Number( int id ) => _ints.TryGetValue( id, out var x ) ? x.Of : null;

	int IndexOf( State s, Sm4Index index )
	{
		if ( index.Relative is null ) return index.Offset;
		int r = Read( s, index.Relative )[0];
		if ( !IsConst( r ) ) throw new Unsupported( "relative index" );
		return index.Offset + (int)Bits( Nodes[r].Value );
	}

	void Write( State s, Sm4Operand dest, int[] value, bool saturate )
	{
		int[] target;
		switch ( dest.Type )
		{
			case Sm4OperandType.Temp: target = s.Temps[Math.Min( dest.Index[0].Offset, s.Temps.Length - 1 )]; break;
			case Sm4OperandType.Output: target = s.Outputs[Math.Clamp( dest.Index[0].Offset, 0, s.Outputs.Length - 1 )]; break;
			case Sm4OperandType.IndexableTemp:
				if ( !s.Indexable.TryGetValue( dest.Index[0].Offset, out var x ) ) return;
				target = x[Math.Clamp( IndexOf( s, dest.Index[1] ), 0, x.Length - 1 )];
				break;
			default: return;
		}
		for ( int i = 0; i < 4; i++ )
		{
			if ( (dest.Mask & (1 << i)) == 0 ) continue;
			int made = _engine is not null && Nodes[value[i]].Op == ScalarOp.Unknown ? Engine( (_running, dest.Type, dest.Index[0].Offset), i ) : value[i];
			target[i] = saturate ? Make( ScalarOp.Sat, made ) : made;
		}
	}

	// Building nodes, folding what's constant.

	public bool IsConst( int id ) => Nodes[id].Op == ScalarOp.Const;

	// Kept apart by their bits: -0 isn't 0 to what divides by it.
	public int Const( float value ) => Add( new Node( ScalarOp.Const, 0, 0, 0, value, BitConverter.SingleToInt32Bits( value ), 0 ) );

	int Raw( uint bits ) => Const( BitConverter.Int32BitsToSingle( (int)bits ) );

	public int Input( int register, int component ) => Add( new Node( ScalarOp.Input, 0, 0, 0, 0, register, component ) );

	int Unknown() => Add( new Node( ScalarOp.Unknown, 0, 0, 0, 0, 0, 0 ) );

	// Of an array, the texture layer gives. A cube map's third coordinate is kept beside the two it's read by.
	int Sample( int register, int u, int v, int? layer, int channel, int across = 0 )
	{
		if ( Nodes[u].Op == ScalarOp.Unknown || Nodes[v].Op == ScalarOp.Unknown || layer is { } l && Nodes[l].Op == ScalarOp.Unknown ) return Unknown();
		return Add( new Node( layer is null ? ScalarOp.Sample : ScalarOp.SampleLayer, u, v, layer ?? across, 0, register, channel ) );
	}

	int Add( Node n )
	{
		if ( _ids.TryGetValue( n, out var id ) ) return id;
		id = Nodes.Count;
		Nodes.Add( n );
		_ids[n] = id;
		return id;
	}

	int Add( int a, int b ) => Make( ScalarOp.Add, a, b );
	int Mul( int a, int b ) => Make( ScalarOp.Mul, a, b );
	int Max( int a, int b ) => Make( ScalarOp.Max, a, b );
	int Mad( int a, int b, int c ) => Make( ScalarOp.Mad, a, b, c );

	int Select( int c, int a, int b, bool mask = false )
	{
		int id = Make( ScalarOp.Select, c, a, b );
		if ( mask || (_masks.Contains( a ) || IsConst( a ) && Nodes[a].Value is 0 or 1) && (_masks.Contains( b ) || IsConst( b ) && Nodes[b].Value is 0 or 1) ) _masks.Add( id );
		return id;
	}

	public int Make( ScalarOp op, int a, int b = 0, int c = 0 )
	{
		var na = Nodes[a];
		int arity = Arity( op );
		bool unknown = na.Op == ScalarOp.Unknown || arity > 1 && Nodes[b].Op == ScalarOp.Unknown || arity > 2 && Nodes[c].Op == ScalarOp.Unknown;
		bool constant = na.Op == ScalarOp.Const && (arity < 2 || Nodes[b].Op == ScalarOp.Const) && (arity < 3 || Nodes[c].Op == ScalarOp.Const);
		float x = na.Value, y = arity > 1 ? Nodes[b].Value : 0, z = arity > 2 ? Nodes[c].Value : 0;

		switch ( op )
		{
			case ScalarOp.Select:
				if ( IsConst( a ) ) return Bits( x ) != 0 ? b : c;
				if ( b == c ) return b;
				if ( na.Op == ScalarOp.Unknown ) return Unknown();
				break;
			case ScalarOp.Mul:
				if ( IsConst( a ) && x == 0 || IsConst( b ) && y == 0 ) return Zero;
				if ( IsConst( a ) && x == 1 ) return b;
				if ( IsConst( b ) && y == 1 ) return a;
				break;
			case ScalarOp.Add:
				if ( IsConst( a ) && x == 0 ) return b;
				if ( IsConst( b ) && y == 0 ) return a;
				if ( na.Op == ScalarOp.Neg && na.A == b || Nodes[b].Op == ScalarOp.Neg && Nodes[b].A == a ) return Zero;
				break;
			case ScalarOp.Mad:
				if ( IsConst( a ) && x == 0 || IsConst( b ) && y == 0 ) return c;
				if ( IsConst( a ) && x == 1 ) return Add( b, c );
				if ( IsConst( b ) && y == 1 ) return Add( a, c );
				if ( IsConst( c ) && z == 0 ) return Mul( a, b );
				break;
			case ScalarOp.Neg:
				if ( na.Op == ScalarOp.Neg ) return na.A;
				break;
			case ScalarOp.Sat:
				if ( na.Op == ScalarOp.Sat ) return a;
				break;
		}
		if ( unknown ) return Unknown();
		if ( constant ) return Const( Fold( op, x, y, z ) );
		return Add( new Node( op, a, arity > 1 ? b : 0, arity > 2 ? c : 0, 0, 0, 0 ) );
	}

	public static int Arity( ScalarOp op ) => op switch
	{
		ScalarOp.Const or ScalarOp.Input or ScalarOp.Unknown => 0,
		ScalarOp.Mad or ScalarOp.Select or ScalarOp.SampleLayer => 3,
		ScalarOp.Add or ScalarOp.Mul or ScalarOp.Div or ScalarOp.Min or ScalarOp.Max or ScalarOp.Lt or ScalarOp.Ge or ScalarOp.Eq or ScalarOp.Ne or ScalarOp.Sample => 2,
		_ => 1,
	};

	public static float Fold( ScalarOp op, float a, float b, float c ) => op switch
	{
		ScalarOp.Add => a + b,
		ScalarOp.Mul => a * b,
		ScalarOp.Mad => a * b + c,
		ScalarOp.Div => a / b,
		ScalarOp.Min => MathF.Min( a, b ),
		ScalarOp.Max => MathF.Max( a, b ),
		ScalarOp.Sqrt => MathF.Sqrt( a ),
		ScalarOp.Rsq => 1f / MathF.Sqrt( a ),
		ScalarOp.Exp2 => MathF.Pow( 2, a ),
		ScalarOp.Log2 => MathF.Log2( a ),
		ScalarOp.Frac => a - MathF.Floor( a ),
		ScalarOp.Floor => MathF.Floor( a ),
		ScalarOp.Ceil => MathF.Ceiling( a ),
		ScalarOp.Round => MathF.Round( a, MidpointRounding.ToEven ),
		ScalarOp.Trunc => MathF.Truncate( a ),
		ScalarOp.Lt => a < b ? 1 : 0,
		ScalarOp.Ge => a >= b ? 1 : 0,
		ScalarOp.Eq => a == b ? 1 : 0,
		ScalarOp.Ne => a != b ? 1 : 0,
		ScalarOp.Select => a != 0 ? b : c,
		ScalarOp.Sin => MathF.Sin( a ),
		ScalarOp.Cos => MathF.Cos( a ),
		ScalarOp.Sat => float.IsNaN( a ) ? 0 : Math.Clamp( a, 0, 1 ),
		ScalarOp.Abs => MathF.Abs( a ),
		ScalarOp.Neg => -a,
		_ => 0,
	};

	static uint Bits( float f ) => (uint)BitConverter.SingleToInt32Bits( f );

	// Expressions built over this shader's nodes after it's read (a G-buffer's encodings undone, say).
	public int Combine( ScalarOp op, int a, int b = 0, int c = 0 ) => Make( op, a, b, c );

	/// <summary>An expression with its reads of some texture registers as zero.</summary>
	public int Without( int root, Func<int, bool> texture )
	{
		var made = new Dictionary<int, int>();
		foreach ( var id in Reach( new[] { root } ).OrderBy( x => x ).ToList() )
		{
			var n = Nodes[id];
			int arity = Arity( n.Op );
			if ( n.Reads ) made[id] = texture( n.Register ) ? Zero : Sample( n.Register, made[n.A], made[n.B], arity > 2 ? made[n.C] : null, n.Channel );
			else made[id] = arity == 0 ? id : Make( n.Op, made[n.A], arity > 1 ? made[n.B] : 0, arity > 2 ? made[n.C] : 0 );
		}
		return made[root];
	}

	/// <summary>An expression with the nodes <paramref name="value"/> gives another for replaced by it.</summary>
	public int Replace( int root, Func<int, int?> value ) => Replace( new[] { root }, value )[0];

	public int[] Replace( IReadOnlyList<int> roots, Func<int, int?> value )
	{
		var made = new Dictionary<int, int>();
		foreach ( var id in Reach( roots ).OrderBy( x => x ).ToList() )
		{
			var n = Nodes[id];
			int arity = Arity( n.Op );
			if ( value( id ) is { } other ) made[id] = other;
			else if ( n.Reads ) made[id] = Sample( n.Register, made[n.A], made[n.B], arity > 2 ? made[n.C] : null, n.Channel );
			else made[id] = arity == 0 ? id : Make( n.Op, made[n.A], arity > 1 ? made[n.B] : 0, arity > 2 ? made[n.C] : 0 );
		}
		return roots.Select( x => made[x] ).ToArray();
	}

	/// <summary>The nodes an expression reads, itself included.</summary>
	public HashSet<int> Reach( IEnumerable<int> roots )
	{
		var seen = new HashSet<int>();
		var stack = new Stack<int>( roots );
		while ( stack.Count > 0 )
		{
			int id = stack.Pop();
			if ( !seen.Add( id ) ) continue;
			var n = Nodes[id];
			int arity = Arity( n.Op );
			if ( arity > 0 ) stack.Push( n.A );
			if ( arity > 1 ) stack.Push( n.B );
			if ( arity > 2 ) stack.Push( n.C );
		}
		return seen;
	}

	/// <summary>Every node's value for one pixel: inputs by register and component, texture reads by register, place, layer and component.</summary>
	public float[] Evaluate( Func<int, int, float> input, Func<int, float, float, float, int, float> sample, int upTo = -1 )
	{
		int count = upTo < 0 ? Nodes.Count : upTo + 1;
		var v = new float[count];
		for ( int i = 0; i < count; i++ )
		{
			var n = Nodes[i];
			v[i] = n.Op switch
			{
				ScalarOp.Const => n.Value,
				ScalarOp.Input => input( n.Register, n.Channel ),
				ScalarOp.Unknown => float.NaN,
				ScalarOp.Sample => sample( n.Register, v[n.A], v[n.B], 0, n.Channel ),
				ScalarOp.SampleLayer => sample( n.Register, v[n.A], v[n.B], v[n.C], n.Channel ),
				ScalarOp.Select => v[n.A] != 0 ? v[n.B] : v[n.C],
				_ => Fold( n.Op, v[n.A], Arity( n.Op ) > 1 ? v[n.B] : 0, Arity( n.Op ) > 2 ? v[n.C] : 0 ),
			};
		}
		return v;
	}
}
