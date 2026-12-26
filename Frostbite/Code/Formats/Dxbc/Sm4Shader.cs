using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace Frostbite.Dxbc;

/// <summary>
/// A compiled DXBC shader, of shader model 4 or 5.
/// </summary>
public sealed class Sm4Shader
{
	// The shader stage: 0 pixel, 1 vertex, 2 geometry.
	public int Stage { get; private set; } = -1;
	public List<Sm4Instruction> Instructions { get; } = new();
	public int TempCount { get; private set; }
	public Dictionary<int, int> IndexableTemps { get; } = new();
	public uint[] ImmediateConstants { get; private set; } = Array.Empty<uint>();
	public List<Sm4Signature> Inputs { get; } = new();
	public List<Sm4Signature> Outputs { get; } = new();
	// Texture bindings; Dimension is a D3D_SRV_DIMENSION.
	public List<(int Register, int Dimension, string Name)> Textures { get; } = new();
	// The registers its code declares cube maps in.
	public HashSet<int> Cubes { get; } = new();
	// And arrays of 2D textures.
	public HashSet<int> Arrays { get; } = new();

	public static Sm4Shader Read( byte[] data, int at ) => Read( data, at, true );
	public static Sm4Shader Peek( byte[] data, int at ) => Read( data, at, false );

	static Sm4Shader Read( byte[] data, int at, bool withCode )
	{
		if ( at < 0 || at + 32 > data.Length || data.AsSpan( at, 4 ).SequenceEqual( "DXBC"u8 ) == false ) return null;
		int size = (int)U32( data, at + 24 ), chunks = (int)U32( data, at + 28 );
		if ( size <= 0 || at + size > data.Length || chunks <= 0 || chunks > 64 ) return null;
		var shader = new Sm4Shader();
		bool code = false;
		for ( int c = 0; c < chunks; c++ )
		{
			int o = at + (int)U32( data, at + 32 + c * 4 );
			if ( o + 8 > at + size ) return null;
			var tag = Encoding.ASCII.GetString( data, o, 4 );
			int length = (int)U32( data, o + 4 );
			int body = o + 8;
			if ( body + length > at + size ) return null;
			switch ( tag )
			{
				case "SHDR":
				case "SHEX": code = withCode ? shader.ReadCode( data, body, length ) : true; if ( !withCode ) shader.Stage = (int)(U32( data, body ) >> 16); break;
				case "ISGN": ReadSignature( data, body, shader.Inputs ); break;
				case "OSGN": ReadSignature( data, body, shader.Outputs ); break;
				case "RDEF": shader.ReadResources( data, body ); break;
			}
		}
		return code ? shader : null;
	}

	public static int SizeOf( byte[] data, int at ) => at + 28 <= data.Length ? (int)U32( data, at + 24 ) : 0;

	public static int StageOf( byte[] data, int at )
	{
		if ( at + 32 > data.Length ) return -1;
		int chunks = (int)U32( data, at + 28 );
		if ( chunks <= 0 || chunks > 64 || at + 32 + chunks * 4 > data.Length ) return -1;
		for ( int c = 0; c < chunks; c++ )
		{
			int o = at + (int)U32( data, at + 32 + c * 4 );
			if ( o < 0 || o + 12 > data.Length ) return -1;
			if ( data.AsSpan( o, 4 ).SequenceEqual( "SHDR"u8 ) || data.AsSpan( o, 4 ).SequenceEqual( "SHEX"u8 ) ) return (int)(U32( data, o + 8 ) >> 16);
		}
		return -1;
	}

	static void ReadSignature( byte[] data, int body, List<Sm4Signature> list )
	{
		int count = (int)U32( data, body );
		for ( int i = 0; i < count && body + 8 + i * 24 + 24 <= data.Length; i++ )
		{
			int e = body + 8 + i * 24;
			list.Add( new Sm4Signature( CString( data, body + (int)U32( data, e ) ), (int)U32( data, e + 4 ), (int)U32( data, e + 8 ), (int)U32( data, e + 16 ), data[e + 20], U32( data, e + 12 ) is 1 or 2 ) );
		}
	}

	public List<(int Slot, string Name, int Offset, int Size, float[] Default)> Variables { get; } = new();
	/// <summary>Which of the variables the code reads: a buffer lists all it holds.</summary>
	public HashSet<string> Used { get; } = new();

	void ReadResources( byte[] data, int body )
	{
		int buffers = (int)U32( data, body ), bufferOffset = (int)U32( data, body + 4 );
		int count = (int)U32( data, body + 8 ), offset = (int)U32( data, body + 12 );
		var slots = new Dictionary<string, int>();
		for ( int i = 0; i < count; i++ )
		{
			int e = body + offset + i * 32;
			if ( e + 32 <= data.Length && U32( data, e + 4 ) == 0 ) slots[CString( data, body + (int)U32( data, e ) )] = (int)U32( data, e + 20 );
		}
		// The target version's major number: shader model 5's variable records are 40 bytes, 4's 24.
		int major = data[body + 17];
		int varSize = major >= 5 ? 40 : 24;
		for ( int b = 0; b < buffers; b++ )
		{
			int e = body + bufferOffset + b * 24;
			if ( e + 24 > data.Length ) break;
			var name = CString( data, body + (int)U32( data, e ) );
			int vars = (int)U32( data, e + 4 ), varOffset = (int)U32( data, e + 8 );
			int slot = slots.TryGetValue( name, out var s ) ? s : -1;
			for ( int v = 0; v < vars; v++ )
			{
				int ve = body + varOffset + v * varSize;
				if ( ve + 24 > data.Length ) break;
				int start = (int)U32( data, ve + 4 ), size = (int)U32( data, ve + 8 ), defOffset = (int)U32( data, ve + 20 );
				float[] def = null;
				if ( defOffset != 0 && body + defOffset + size <= data.Length )
				{
					def = new float[size / 4];
					for ( int k = 0; k < def.Length; k++ ) def[k] = BitConverter.Int32BitsToSingle( (int)U32( data, body + defOffset + k * 4 ) );
				}
				var variable = CString( data, body + (int)U32( data, ve ) );
				Variables.Add( (slot, variable, start, size, def) );
				if ( (U32( data, ve + 12 ) & 2) != 0 ) Used.Add( variable ); // D3D_SVF_USED
			}
		}

		for ( int i = 0; i < count; i++ )
		{
			int e = body + offset + i * 32;
			if ( e + 32 > data.Length ) return;
			if ( U32( data, e + 4 ) != 2 ) continue; // D3D_SIT_TEXTURE
			Textures.Add( ((int)U32( data, e + 20 ), (int)U32( data, e + 12 ), CString( data, body + (int)U32( data, e ) )) );
		}
	}

	bool ReadCode( byte[] data, int body, int length )
	{
		var tokens = new uint[length / 4];
		for ( int i = 0; i < tokens.Length; i++ ) tokens[i] = U32( data, body + i * 4 );
		if ( tokens.Length < 2 ) return false;
		Stage = (int)(tokens[0] >> 16);
		int end = Math.Min( tokens.Length, (int)tokens[1] );
		int p = 2;
		while ( p < end )
		{
			uint token = tokens[p];
			int opcode = (int)(token & 0x7FF);
			int len = (int)((token >> 24) & 0x7F);
			if ( opcode == (int)Sm4Op.CustomData )
			{
				len = (int)tokens[p + 1];
				if ( (token >> 11) == 3 ) ImmediateConstants = tokens.AsSpan( p + 2, Math.Max( 0, len - 2 ) ).ToArray();
			}
			if ( len <= 0 || p + len > end ) return false;

			if ( opcode == (int)Sm4Op.DclResource && (token >> 11 & 31) is 6 or 10 ) Cubes.Add( (int)tokens[p + 2] );
			if ( opcode == (int)Sm4Op.DclResource && (token >> 11 & 31) == 8 ) Arrays.Add( (int)tokens[p + 2] );
			if ( opcode == (int)Sm4Op.DclTemps ) TempCount = (int)tokens[p + 1];
			else if ( opcode == (int)Sm4Op.DclIndexableTemp ) IndexableTemps[(int)tokens[p + 1]] = (int)tokens[p + 2];
			else if ( opcode < (int)Sm4Op.DclResource || opcode >= (int)Sm4Op.Lod && opcode is < (int)Sm4Op.DclStream or > (int)Sm4Op.DclResourceStructured )
			{
				if ( opcode != (int)Sm4Op.CustomData ) Instructions.Add( ReadInstruction( tokens, p, len ) );
			}
			p += len;
		}
		Link();
		return true;
	}

	static Sm4Instruction ReadInstruction( uint[] tokens, int p, int len )
	{
		uint token = tokens[p];
		var ins = new Sm4Instruction
		{
			Op = (Sm4Op)(token & 0x7FF),
			Saturate = (token & 0x2000) != 0,
			NonZero = (token & 0x40000) != 0,
		};
		int q = p + 1;
		// Extended opcode tokens are skipped.
		bool extended = (token & 0x80000000) != 0;
		while ( extended && q < p + len ) { extended = (tokens[q] & 0x80000000) != 0; q++; }
		var operands = new List<Sm4Operand>();
		while ( q < p + len ) operands.Add( ReadOperand( tokens, ref q ) );
		ins.Operands = operands.ToArray();
		return ins;
	}

	static Sm4Operand ReadOperand( uint[] tokens, ref int q )
	{
		uint token = tokens[q++];
		var op = new Sm4Operand { Type = (Sm4OperandType)((token >> 12) & 0xFF) };
		int components = (int)(token & 3);
		op.Swizzle = new byte[] { 0, 1, 2, 3 };
		op.Mask = 0xF;
		if ( components == 1 ) { op.Swizzle = new byte[] { 0, 0, 0, 0 }; op.Mask = 1; }
		else if ( components == 2 )
		{
			int mode = (int)((token >> 2) & 3);
			if ( mode == 0 ) op.Mask = (int)((token >> 4) & 0xF);
			else if ( mode == 1 ) for ( int i = 0; i < 4; i++ ) op.Swizzle[i] = (byte)((token >> (4 + i * 2)) & 3);
			else { byte s = (byte)((token >> 4) & 3); op.Swizzle = new[] { s, s, s, s }; op.Mask = 1 << s; }
		}
		op.Components = components == 1 ? 1 : 4;
		int dims = (int)((token >> 20) & 3);
		bool ext = (token & 0x80000000) != 0;
		while ( ext )
		{
			uint e = tokens[q++];
			ext = (e & 0x80000000) != 0;
			if ( (e & 0x3F) == 1 ) op.Modifier = (int)((e >> 6) & 0xFF);
		}
		if ( op.Type == Sm4OperandType.Immediate32 )
		{
			op.Immediate = new uint[4];
			if ( components == 1 ) { uint v = tokens[q++]; op.Immediate[0] = op.Immediate[1] = op.Immediate[2] = op.Immediate[3] = v; }
			else for ( int i = 0; i < 4; i++ ) op.Immediate[i] = tokens[q++];
			return op;
		}
		if ( op.Type == Sm4OperandType.Immediate64 ) { q += components == 1 ? 2 : 8; return op; }
		op.Index = new Sm4Index[dims];
		for ( int d = 0; d < dims; d++ )
		{
			int rep = (int)((token >> (22 + d * 3)) & 7);
			var index = new Sm4Index();
			if ( rep == 0 ) index.Offset = (int)tokens[q++];
			else if ( rep == 1 ) { index.Offset = (int)tokens[q + 1]; q += 2; }
			else if ( rep == 2 ) index.Relative = ReadOperand( tokens, ref q );
			else if ( rep == 3 ) { index.Offset = (int)tokens[q++]; index.Relative = ReadOperand( tokens, ref q ); }
			else { index.Offset = (int)tokens[q + 1]; q += 2; index.Relative = ReadOperand( tokens, ref q ); }
			op.Index[d] = index;
		}
		return op;
	}

	void Link()
	{
		var stack = new Stack<int>();
		var loops = new Stack<int>();
		for ( int i = 0; i < Instructions.Count; i++ )
		{
			var ins = Instructions[i];
			switch ( ins.Op )
			{
				case Sm4Op.If: stack.Push( i ); break;
				case Sm4Op.Else: { int f = stack.Pop(); Instructions[f].Jump = i; stack.Push( i ); break; }
				case Sm4Op.EndIf: { int f = stack.Pop(); Instructions[f].Jump = i; if ( Instructions[f].Op == Sm4Op.Else ) Instructions[f].Jump = i; break; }
				case Sm4Op.Loop: stack.Push( i ); loops.Push( i ); break;
				case Sm4Op.EndLoop: { int l = stack.Pop(); loops.Pop(); Instructions[l].Jump = i; ins.Jump = l; break; }
				case Sm4Op.Switch: stack.Push( i ); loops.Push( i ); break;
				case Sm4Op.EndSwitch: { int s = stack.Pop(); loops.Pop(); Instructions[s].Jump = i; break; }
			}
			if ( ins.Op is Sm4Op.Break or Sm4Op.BreakC or Sm4Op.Continue or Sm4Op.ContinueC && loops.Count > 0 ) ins.Loop = loops.Peek();
		}
	}

	static string CString( byte[] data, int o )
	{
		if ( o < 0 || o >= data.Length ) return "";
		int end = Array.IndexOf( data, (byte)0, o );
		return end < 0 ? "" : Encoding.ASCII.GetString( data, o, end - o );
	}

	static uint U32( byte[] data, int o ) => BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( o ) );
}

public sealed record Sm4Signature( string Name, int Index, int SystemValue, int Register, int Mask, bool Integer );

public sealed class Sm4Instruction
{
	public Sm4Op Op;
	public bool Saturate;
	public bool NonZero;
	public Sm4Operand[] Operands;
	public int Jump = -1;
	public int Loop = -1;
}

public sealed class Sm4Operand
{
	public Sm4OperandType Type;
	public int Components;
	public int Mask;
	public byte[] Swizzle;
	// The operand modifier: 1 negate, 2 absolute, 3 both.
	public int Modifier;
	public uint[] Immediate;
	public Sm4Index[] Index;
}

public sealed class Sm4Index
{
	public int Offset;
	public Sm4Operand Relative;
}

public enum Sm4OperandType
{
	Temp = 0, Input = 1, Output = 2, IndexableTemp = 3, Immediate32 = 4, Immediate64 = 5, Sampler = 6, Resource = 7,
	ConstantBuffer = 8, ImmediateConstantBuffer = 9, Label = 10, PrimitiveId = 11, OutputDepth = 12, Null = 13,
}

public enum Sm4Op
{
	Add, And, Break, BreakC, Call, CallC, Case, Continue, ContinueC, Cut, Default, DerivRtx, DerivRty, Discard, Div, Dp2,
	Dp3, Dp4, Else, Emit, EmitThenCut, EndIf, EndLoop, EndSwitch, Eq, Exp, Frc, FtoI, FtoU, Ge, IAdd, If, IEq, IGe, ILt,
	IMad, IMax, IMin, IMul, INe, INeg, IShl, IShr, ItoF, Label, Ld, LdMs, Log, Loop, Lt, Mad, Min, Max, CustomData, Mov,
	MovC, Mul, Ne, Nop, Not, Or, ResInfo, Ret, RetC, RoundNe, RoundNi, RoundPi, RoundZ, Rsq, Sample, SampleC, SampleCLz,
	SampleL, SampleD, SampleB, Sqrt, Switch, SinCos, UDiv, ULt, UGe, UMul, UMad, UMax, UMin, UShr, UtoF, Xor,
	DclResource, DclConstantBuffer, DclSampler, DclIndexRange, DclGsOutputTopology, DclGsInputPrimitive,
	DclMaxOutputVertexCount, DclInput, DclInputSgv, DclInputSiv, DclInputPs, DclInputPsSgv, DclInputPsSiv, DclOutput,
	DclOutputSgv, DclOutputSiv, DclTemps, DclIndexableTemp, DclGlobalFlags, Reserved, Lod, Gather4, SamplePos, SampleInfo,
	// Shader model 5's.
	Reserved1, HsDecls, HsControlPointPhase, HsForkPhase, HsJoinPhase, EmitStream, CutStream, EmitThenCutStream, InterfaceCall,
	BufInfo, DerivRtxCoarse, DerivRtxFine, DerivRtyCoarse, DerivRtyFine, Gather4C, Gather4Po, Gather4PoC, Rcp, F32ToF16, F16ToF32,
	UAddC, USubB, CountBits, FirstBitHi, FirstBitLo, FirstBitSHi, UBfe, IBfe, Bfi, BfRev, SwapC,
	DclStream, DclResourceRaw = 161, DclResourceStructured, LdUavTyped, StoreUavTyped, LdRaw, StoreRaw, LdStructured,
}
