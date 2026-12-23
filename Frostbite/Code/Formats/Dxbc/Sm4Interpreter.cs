using System;
using System.Collections.Generic;

namespace Frostbite.Dxbc;

/// <summary>
/// Runs an &lt;see cref="Sm4Shader"/> on the CPU.
/// </summary>
public sealed class Sm4Interpreter
{
	public delegate (float X, float Y, float Z, float W) SampleTexture( int instruction, int register, float u, float v, float w );

	readonly Sm4Shader _shader;
	readonly uint[][] _temps;
	readonly Dictionary<int, uint[][]> _indexable = new();
	public float[][] Inputs { get; } = new float[32][];
	public float[][] Outputs { get; } = new float[8][];
	// Constant buffers by slot, four floats an element; missing ones read 0.
	public Dictionary<int, float[]> Constants { get; } = new();
	// A texture read: rgba before the swizzle.
	public SampleTexture Sample { get; set; }
	public bool Discarded { get; private set; }

	public Sm4Interpreter( Sm4Shader shader )
	{
		_shader = shader;
		_temps = new uint[Math.Max( 1, shader.TempCount )][];
		for ( int i = 0; i < _temps.Length; i++ ) _temps[i] = new uint[4];
		foreach ( var (reg, size) in shader.IndexableTemps )
		{
			var x = new uint[Math.Max( 1, size )][];
			for ( int i = 0; i < x.Length; i++ ) x[i] = new uint[4];
			_indexable[reg] = x;
		}
		for ( int i = 0; i < Inputs.Length; i++ ) Inputs[i] = new float[4];
	}

	// Runs from the top; false if it ran past the step limit.
	public bool Run( int limit = 200000 )
	{
		for ( int i = 0; i < Outputs.Length; i++ ) Outputs[i] = new float[4];
		foreach ( var t in _temps ) Array.Clear( t );
		Discarded = false;
		var list = _shader.Instructions;
		var switchValue = new Dictionary<int, uint>();
		int pc = 0, steps = 0;
		while ( pc < list.Count )
		{
			if ( ++steps > limit ) return false;
			var ins = list[pc];
			var ops = ins.Operands;
			switch ( ins.Op )
			{
				case Sm4Op.Ret: return true;
				case Sm4Op.RetC: if ( Test( ins, ops[0] ) ) return true; break;
				case Sm4Op.Discard: if ( Test( ins, ops[0] ) ) { Discarded = true; return true; } break;
				case Sm4Op.If: if ( !Test( ins, ops[0] ) ) { pc = ins.Jump + 1; continue; } break;
				case Sm4Op.Else: pc = ins.Jump + 1; continue;
				case Sm4Op.EndIf: break;
				case Sm4Op.Loop: break;
				case Sm4Op.EndLoop: pc = ins.Jump + 1; continue;
				case Sm4Op.Break: pc = list[ins.Loop].Jump + 1; continue;
				case Sm4Op.BreakC: if ( Test( ins, ops[0] ) ) { pc = list[ins.Loop].Jump + 1; continue; } break;
				case Sm4Op.Continue: pc = ins.Loop + 1; continue;
				case Sm4Op.ContinueC: if ( Test( ins, ops[0] ) ) { pc = ins.Loop + 1; continue; } break;
				case Sm4Op.Switch:
				{
					uint value = Read( ops[0] )[0];
					// To the matching case, else default, else past the end.
					int depth = 0, target = -1, fallback = -1;
					for ( int j = pc + 1; j < ins.Jump; j++ )
					{
						var o = list[j].Op;
						if ( o is Sm4Op.Switch ) depth++;
						else if ( o is Sm4Op.EndSwitch ) depth--;
						else if ( depth == 0 && o == Sm4Op.Case && list[j].Operands[0].Immediate[0] == value ) { target = j; break; }
						else if ( depth == 0 && o == Sm4Op.Default && fallback < 0 ) fallback = j;
					}
					pc = (target >= 0 ? target : fallback >= 0 ? fallback : ins.Jump) + 1;
					continue;
				}
				case Sm4Op.Case: case Sm4Op.Default: case Sm4Op.EndSwitch: case Sm4Op.Nop: case Sm4Op.Label: break;
				case Sm4Op.Call: case Sm4Op.CallC: case Sm4Op.Emit: case Sm4Op.Cut: case Sm4Op.EmitThenCut: return false;
				default: Execute( pc, ins, ops ); break;
			}
			pc++;
		}
		return true;
	}

	bool Test( Sm4Instruction ins, Sm4Operand op ) => (Read( op )[0] != 0) == ins.NonZero;

	void Execute( int pc, Sm4Instruction ins, Sm4Operand[] ops )
	{
		var r = new uint[4];
		switch ( ins.Op )
		{
			case Sm4Op.Sample: case Sm4Op.SampleL: case Sm4Op.SampleB: case Sm4Op.SampleD: case Sm4Op.SampleC: case Sm4Op.SampleCLz: case Sm4Op.Gather4:
			{
				var c = F( ops[1] );
				var res = ops[2];
				var (x, y, z, w) = Sample?.Invoke( pc, res.Index[0].Offset, c[0], c[1], c[2] ) ?? (0, 0, 0, 0);
				var texel = new[] { x, y, z, w };
				if ( ins.Op is Sm4Op.SampleC or Sm4Op.SampleCLz ) { float cmp = F( ops[4] )[0]; float v = texel[0] >= cmp ? 1 : 0; texel = new[] { v, v, v, v }; }
				for ( int i = 0; i < 4; i++ ) r[i] = Bits( texel[res.Swizzle[i]] );
				Write( ops[0], r, ins.Saturate, true );
				return;
			}
			case Sm4Op.Ld: case Sm4Op.LdMs:
			{
				var c = Read( ops[1] );
				var res = ops[2];
				var (x, y, z, w) = Sample?.Invoke( pc, res.Index[0].Offset, (int)c[0], (int)c[1], (int)c[2] ) ?? (0, 0, 0, 0);
				var texel = new[] { x, y, z, w };
				for ( int i = 0; i < 4; i++ ) r[i] = Bits( texel[res.Swizzle[i]] );
				Write( ops[0], r, ins.Saturate, true );
				return;
			}
			case Sm4Op.ResInfo:
			{
				for ( int i = 0; i < 4; i++ ) r[i] = Bits( i < 2 ? 1024 : 1 );
				var res = ops[2];
				var s = new uint[4];
				for ( int i = 0; i < 4; i++ ) s[i] = r[res.Swizzle[i]];
				Write( ops[0], s, ins.Saturate, true );
				return;
			}
			case Sm4Op.Lod: case Sm4Op.SampleInfo: case Sm4Op.SamplePos: case Sm4Op.DerivRtx: case Sm4Op.DerivRty:
				Write( ops[0], r, false, false );
				return;
			case Sm4Op.SinCos:
			{
				var a = F( ops[2] );
				if ( ops[0].Type != Sm4OperandType.Null ) { var s = new uint[4]; for ( int i = 0; i < 4; i++ ) s[i] = Bits( MathF.Sin( a[i] ) ); Write( ops[0], s, ins.Saturate, true ); }
				if ( ops[1].Type != Sm4OperandType.Null ) { var s = new uint[4]; for ( int i = 0; i < 4; i++ ) s[i] = Bits( MathF.Cos( a[i] ) ); Write( ops[1], s, ins.Saturate, true ); }
				return;
			}
			case Sm4Op.UDiv:
			{
				var a = Read( ops[2] ); var b = Read( ops[3] );
				var q = new uint[4]; var m = new uint[4];
				for ( int i = 0; i < 4; i++ ) { q[i] = b[i] == 0 ? uint.MaxValue : a[i] / b[i]; m[i] = b[i] == 0 ? uint.MaxValue : a[i] % b[i]; }
				if ( ops[0].Type != Sm4OperandType.Null ) Write( ops[0], q, false, false );
				if ( ops[1].Type != Sm4OperandType.Null ) Write( ops[1], m, false, false );
				return;
			}
			case Sm4Op.IMul: case Sm4Op.UMul:
			{
				var a = Read( ops[2], true ); var b = Read( ops[3], true );
				var lo = new uint[4]; var hi = new uint[4];
				for ( int i = 0; i < 4; i++ )
				{
					if ( ins.Op == Sm4Op.IMul ) { long p = (long)(int)a[i] * (int)b[i]; lo[i] = (uint)p; hi[i] = (uint)(p >> 32); }
					else { ulong p = (ulong)a[i] * b[i]; lo[i] = (uint)p; hi[i] = (uint)(p >> 32); }
				}
				if ( ops[0].Type != Sm4OperandType.Null ) Write( ops[0], hi, false, false );
				if ( ops[1].Type != Sm4OperandType.Null ) Write( ops[1], lo, false, false );
				return;
			}
		}

		bool integer = IsInteger( ins.Op );
		if ( ins.Op is Sm4Op.Dp2 or Sm4Op.Dp3 or Sm4Op.Dp4 )
		{
			var a = F( ops[1] ); var b = F( ops[2] );
			int n = ins.Op == Sm4Op.Dp2 ? 2 : ins.Op == Sm4Op.Dp3 ? 3 : 4;
			float d = 0;
			for ( int i = 0; i < n; i++ ) d += a[i] * b[i];
			for ( int i = 0; i < 4; i++ ) r[i] = Bits( d );
			Write( ops[0], r, ins.Saturate, true );
			return;
		}

		var s0 = ops.Length > 1 ? Read( ops[1], integer ) : null;
		var s1 = ops.Length > 2 ? Read( ops[2], integer ) : null;
		var s2 = ops.Length > 3 ? Read( ops[3], integer ) : null;
		for ( int i = 0; i < 4; i++ )
		{
			float a = s0 is null ? 0 : Float( s0[i] ), b = s1 is null ? 0 : Float( s1[i] ), c = s2 is null ? 0 : Float( s2[i] );
			r[i] = ins.Op switch
			{
				Sm4Op.Add => Bits( a + b ),
				Sm4Op.Mul => Bits( a * b ),
				Sm4Op.Mad => Bits( a * b + c ),
				Sm4Op.Div => Bits( a / b ),
				Sm4Op.Min => Bits( MathF.Min( a, b ) ),
				Sm4Op.Max => Bits( MathF.Max( a, b ) ),
				Sm4Op.Mov => s0[i],
				Sm4Op.MovC => s0[i] != 0 ? s1[i] : s2[i],
				Sm4Op.Rsq => Bits( 1f / MathF.Sqrt( a ) ),
				Sm4Op.Sqrt => Bits( MathF.Sqrt( a ) ),
				Sm4Op.Exp => Bits( MathF.Pow( 2, a ) ),
				Sm4Op.Log => Bits( MathF.Log2( a ) ),
				Sm4Op.Frc => Bits( a - MathF.Floor( a ) ),
				Sm4Op.RoundNe => Bits( MathF.Round( a, MidpointRounding.ToEven ) ),
				Sm4Op.RoundNi => Bits( MathF.Floor( a ) ),
				Sm4Op.RoundPi => Bits( MathF.Ceiling( a ) ),
				Sm4Op.RoundZ => Bits( MathF.Truncate( a ) ),
				Sm4Op.Eq => a == b ? uint.MaxValue : 0,
				Sm4Op.Ne => a != b ? uint.MaxValue : 0,
				Sm4Op.Lt => a < b ? uint.MaxValue : 0,
				Sm4Op.Ge => a >= b ? uint.MaxValue : 0,
				Sm4Op.FtoI => float.IsNaN( a ) ? 0 : (uint)(int)Math.Clamp( a, int.MinValue, int.MaxValue ),
				Sm4Op.FtoU => float.IsNaN( a ) || a <= 0 ? 0 : (uint)Math.Min( a, uint.MaxValue ),
				Sm4Op.ItoF => Bits( (int)s0[i] ),
				Sm4Op.UtoF => Bits( s0[i] ),
				Sm4Op.And => s0[i] & s1[i],
				Sm4Op.Or => s0[i] | s1[i],
				Sm4Op.Xor => s0[i] ^ s1[i],
				Sm4Op.Not => ~s0[i],
				Sm4Op.IAdd => s0[i] + s1[i],
				Sm4Op.IMad => (uint)((int)s0[i] * (int)s1[i] + (int)s2[i]),
				Sm4Op.UMad => s0[i] * s1[i] + s2[i],
				Sm4Op.IMax => (uint)Math.Max( (int)s0[i], (int)s1[i] ),
				Sm4Op.IMin => (uint)Math.Min( (int)s0[i], (int)s1[i] ),
				Sm4Op.UMax => Math.Max( s0[i], s1[i] ),
				Sm4Op.UMin => Math.Min( s0[i], s1[i] ),
				Sm4Op.INeg => (uint)-(int)s0[i],
				Sm4Op.IShl => s0[i] << (int)(s1[i] & 31),
				Sm4Op.IShr => (uint)((int)s0[i] >> (int)(s1[i] & 31)),
				Sm4Op.UShr => s0[i] >> (int)(s1[i] & 31),
				Sm4Op.IEq => s0[i] == s1[i] ? uint.MaxValue : 0,
				Sm4Op.INe => s0[i] != s1[i] ? uint.MaxValue : 0,
				Sm4Op.ILt => (int)s0[i] < (int)s1[i] ? uint.MaxValue : 0,
				Sm4Op.IGe => (int)s0[i] >= (int)s1[i] ? uint.MaxValue : 0,
				Sm4Op.ULt => s0[i] < s1[i] ? uint.MaxValue : 0,
				Sm4Op.UGe => s0[i] >= s1[i] ? uint.MaxValue : 0,
				_ => 0,
			};
		}
		bool floatResult = ins.Op is not (Sm4Op.Mov or Sm4Op.MovC) ? !integer && ins.Op is not (Sm4Op.Eq or Sm4Op.Ne or Sm4Op.Lt or Sm4Op.Ge or Sm4Op.FtoI or Sm4Op.FtoU) : true;
		Write( ops[0], r, ins.Saturate, floatResult );
	}

	static bool IsInteger( Sm4Op op ) => op is Sm4Op.And or Sm4Op.Or or Sm4Op.Xor or Sm4Op.Not or Sm4Op.IAdd or Sm4Op.IMad or Sm4Op.UMad
		or Sm4Op.IMax or Sm4Op.IMin or Sm4Op.UMax or Sm4Op.UMin or Sm4Op.INeg or Sm4Op.IShl or Sm4Op.IShr or Sm4Op.UShr or Sm4Op.IEq
		or Sm4Op.INe or Sm4Op.ILt or Sm4Op.IGe or Sm4Op.ULt or Sm4Op.UGe or Sm4Op.ItoF or Sm4Op.UtoF;

	float[] F( Sm4Operand op )
	{
		var v = Read( op );
		return new[] { Float( v[0] ), Float( v[1] ), Float( v[2] ), Float( v[3] ) };
	}

	uint[] Read( Sm4Operand op, bool integer = false )
	{
		uint[] raw = op.Type switch
		{
			Sm4OperandType.Immediate32 => op.Immediate,
			Sm4OperandType.Temp => _temps[Math.Min( op.Index[0].Offset, _temps.Length - 1 )],
			Sm4OperandType.Input => FloatBits( Inputs[Math.Clamp( IndexOf( op.Index[0] ), 0, Inputs.Length - 1 )] ),
			Sm4OperandType.Output => FloatBits( Outputs[Math.Clamp( op.Index[0].Offset, 0, Outputs.Length - 1 )] ),
			Sm4OperandType.IndexableTemp => Indexable( op ),
			Sm4OperandType.ConstantBuffer => Constant( op ),
			Sm4OperandType.ImmediateConstantBuffer => Immediate( IndexOf( op.Index[0] ) ),
			_ => new uint[4],
		};
		var v = new uint[4];
		for ( int i = 0; i < 4; i++ ) v[i] = raw[op.Swizzle[i]];
		if ( op.Modifier != 0 )
			for ( int i = 0; i < 4; i++ )
			{
				if ( integer )
				{
					if ( (op.Modifier & 2) != 0 ) v[i] = (uint)Math.Abs( (int)v[i] );
					if ( (op.Modifier & 1) != 0 ) v[i] = (uint)-(int)v[i];
				}
				else
				{
					float f = Float( v[i] );
					if ( (op.Modifier & 2) != 0 ) f = MathF.Abs( f );
					if ( (op.Modifier & 1) != 0 ) f = -f;
					v[i] = Bits( f );
				}
			}
		return v;
	}

	int IndexOf( Sm4Index index ) => index.Offset + (index.Relative is null ? 0 : (int)Read( index.Relative, true )[0]);

	uint[] Indexable( Sm4Operand op )
	{
		if ( !_indexable.TryGetValue( op.Index[0].Offset, out var x ) ) return new uint[4];
		return x[Math.Clamp( IndexOf( op.Index[1] ), 0, x.Length - 1 )];
	}

	uint[] Constant( Sm4Operand op )
	{
		var v = new uint[4];
		if ( !Constants.TryGetValue( op.Index[0].Offset, out var cb ) ) return v;
		int e = IndexOf( op.Index[1] );
		for ( int i = 0; i < 4; i++ ) v[i] = e >= 0 && e * 4 + i < cb.Length ? Bits( cb[e * 4 + i] ) : 0;
		return v;
	}

	uint[] Immediate( int e )
	{
		var v = new uint[4];
		var icb = _shader.ImmediateConstants;
		for ( int i = 0; i < 4; i++ ) v[i] = e >= 0 && e * 4 + i < icb.Length ? icb[e * 4 + i] : 0;
		return v;
	}

	void Write( Sm4Operand dest, uint[] value, bool saturate, bool isFloat )
	{
		uint[] target;
		switch ( dest.Type )
		{
			case Sm4OperandType.Temp: target = _temps[Math.Min( dest.Index[0].Offset, _temps.Length - 1 )]; break;
			case Sm4OperandType.IndexableTemp:
				if ( !_indexable.TryGetValue( dest.Index[0].Offset, out var x ) ) return;
				target = x[Math.Clamp( IndexOf( dest.Index[1] ), 0, x.Length - 1 )];
				break;
			case Sm4OperandType.Output:
			{
				var o = Outputs[Math.Clamp( dest.Index[0].Offset, 0, Outputs.Length - 1 )];
				for ( int i = 0; i < 4; i++ )
					if ( (dest.Mask & (1 << i)) != 0 ) o[i] = Saturated( Float( value[i] ), saturate && isFloat );
				return;
			}
			default: return;
		}
		for ( int i = 0; i < 4; i++ )
			if ( (dest.Mask & (1 << i)) != 0 ) target[i] = saturate && isFloat ? Bits( Saturated( Float( value[i] ), true ) ) : value[i];
	}

	static float Saturated( float f, bool saturate ) => !saturate ? f : float.IsNaN( f ) ? 0 : Math.Clamp( f, 0, 1 );

	static uint[] FloatBits( float[] f ) => new[] { Bits( f[0] ), Bits( f[1] ), Bits( f[2] ), Bits( f[3] ) };

	static uint Bits( float f ) => (uint)BitConverter.SingleToInt32Bits( f );

	static float Float( uint u ) => BitConverter.Int32BitsToSingle( (int)u );
}
