using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Frostbite.IO;

namespace Frostbite.Fb2017;

/// <summary>
/// A compiled render database (a level's rvmdatabase): the shaders each surface is drawn with, and where each takes its
/// textures and constants from. Its records lie type after type, and name each other by a hash of their content.
/// </summary>
public sealed class RvmDatabase
{
	/// <summary>What a shader's constants are filled from.</summary>
	public enum Source { Parameter, CameraPosition, Exposure, Time, Engine }

	public sealed record Constant( int Buffer, int Offset, int Size, Source Source, ulong Parameter, byte[] Default );

	/// <summary>A pixel shader as one of a surface's permutations binds it: parameter keys by register.</summary>
	public sealed class PixelShader
	{
		public byte[] Code { get; init; }
		/// <summary>The vertex shader that fills what it reads; null where the permutation names none.</summary>
		public byte[] Vertex { get; set; }
		/// <summary>Where the vertices it's drawn with keep each of its inputs, by semantic index: a stream, an offset into
		/// its vertices and a component's size.</summary>
		public List<(int Index, int Stream, int Offset, int Size)> Layout { get; } = new();
		public Dictionary<int, ulong> Textures { get; } = new();
		public List<Constant> Constants { get; } = new();
	}

	readonly record struct Records( int Type, int Offset, int Size, int Count );

	// A record's size by its type. The database's table gives only its types' hashes and counts.
	static readonly Dictionary<uint, int> Sizes = new()
	{
		// Types whose names aren't known, by hash.
		[0x1cee5632] = 32, [0x024c0aa3] = 12, [0x3fff936c] = 20, [0xafd54d5e] = 56,
	};

	const string Prefix = "RvmSerializedDb_ns_";
	static readonly uint PermutationSet = Hash( Prefix + "RvmPermutationSet" ), PixelShaderType = Hash( Prefix + "Dx11PsShader" ), VertexShaderType = Hash( Prefix + "Dx11VsShader" ),
		ValueRefType = Hash( Prefix + "ValueRef" ), ZeroType = Hash( Prefix + "DefaultValueZeroMem" ), BlendState = Hash( Prefix + "Dx11SerializedBlendState" );

	// How references name a record: the low bits of its hash; the high ones hold a count or a type.
	const ulong Reference = (1ul << 47) - 1;

	static RvmDatabase()
	{
		void Add( int size, string prefix, string names )
		{
			foreach ( var name in names.Split( ' ' ) ) Sizes[Hash( prefix + name )] = size;
		}
		Add( 1, Prefix, "DefaultValueStructLegacyData" );
		Add( 2, Prefix, "DefaultValueZeroMem DefaultValueSimpleBuffer" );
		Add( 3, Prefix, "WriteOpGroup" );
		Add( 4, Prefix, "DefaultValueSimpleTexture SliceCountInstructionData" );
		Add( 6, Prefix, "BaseShaderState" );
		Add( 8, Prefix, "DefaultValueRef InstructionBatchRef RvmFunctionInputTableIndices SerializedParameterBlockRef RvmPermutationRef ParamDbSerializedHashViewRef RuntimeInstantiatedType RvmFunctionInstanceRef ParamDbKeyRef RvmPermutationLookupTable WriteOp CpuToGpuMatrixInstructionData ShaderStreamableTextureRef ShaderStreamableExternalTextureRef" );
		Add( 12, Prefix, "InstanceTableAssemblyData PreparedVertexStream OffsetTranslationInMatrixInstructionData VectorSubtractInstructionData" );
		Add( 16, Prefix, "SerializedParamDbKey Dx11ApplyParametersBlock Dx11TextureConversionInstructionData ValueRef ParamDbSerializedFilterView CombinedSerializedParameterBlock ParamDbSerializedReadView Dx11ApplyParametersInstructionData Dx11BufferConversionInstructionData Dx11DispatchInstructionData RttiType ShaderStreamableExternalTexture ShaderStreamableTexture" );
		Add( 20, Prefix, "TableAssemblyData Dx11ViewStateInstructionData" );
		Add( 24, Prefix, "InstructionBatch InstanceTableAssemblyInstructionBatchData SerializedParameterBlock Dx11PsShader Dx11HsShader Dx11DsShader DirectInputInstructionData ParamDbSerializedHashView RvmFunctionInstance Settings TableAssemblyInstructionBatchData" );
		Add( 32, Prefix, "RvmDispatch Dx11InputElement" );
		Add( 36, Prefix, "Dx11ShaderDispatchDrawInstructionData" );
		Add( 40, Prefix, "Dx11LegacyVertexBufferConversionInstructionData" );
		Add( 48, Prefix, "RvmFunction" );
		Add( 56, Prefix, "RvmPermutation" );
		Add( 64, Prefix, "Dx11VsShader Dx11Sampler" );
		Add( 80, Prefix, "SurfaceShader" );
		Add( 84, Prefix, "Dx11LegacyDrawStateBuilderData" );
		Add( 104, Prefix, "RvmPermutationSet" );
		Add( 128, Prefix, "Dx11SerializedBlendState" );
		Add( 136, Prefix, "DepthBiasGroupData" );
		Add( 256, Prefix, "Dx11ByteCodeElement" );
		Add( 4096, Prefix, "Dx11BlendStateData" );
		Add( 1, "", "char Boolean Uint8" );
		Add( 2, "", "Uint16" );
		Add( 4, "", "Float32 Int32 Uint32 ShaderDepthBiasGroup RenderDepthMode RvmLegacyOutdoorLightStatus RvmLevelOfDetail ShaderInstancingMethod ShaderRenderMode PrimitiveType ShaderSkinningMethod ShaderGeometrySpace RvmIndexBufferFormat QualityLevel RvmContextSortKeyInfo RvmSlotHandle" );
		Add( 8, "", "Int64 ParamDbHash" );
		Add( 16, "", "Vec StencilState" );
		Add( 20, "RvmLegacyInstructions_ns_", "LegacyInstructionData" );
		Add( 144, "", "ProjectionState RvmLegacyLightProbes" );
		Add( 320, "", "ViewState" );
	}

	readonly byte[] _data;
	readonly uint[] _types;
	readonly Dictionary<ulong, Records> _records = new();
	readonly Dictionary<Guid, List<int>> _sets = new();

	RvmDatabase( byte[] data, uint[] types ) => (_data, _types) = (data, types);

	/// <summary>The surfaces it has shaders for.</summary>
	public IReadOnlyCollection<Guid> Surfaces => _sets.Keys;

	public static RvmDatabase Read( byte[] data, byte[] resMeta )
	{
		int size = BinaryPrimitives.ReadInt32LittleEndian( resMeta.AsSpan( 4 ) );
		int types = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( size + 0x26 ) );
		var hashes = new uint[types];
		var objects = new int[types];
		int at = size + 0x28;
		for ( int t = 0; t < types; t++, at += 16 )
		{
			hashes[t] = BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( at ) );
			objects[t] = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( at + 4 ) );
		}
		at += 8;

		var database = new RvmDatabase( data, hashes );
		int offset = 0;
		for ( int t = 0; t < types; t++ )
		{
			if ( !Sizes.TryGetValue( hashes[t], out int record ) ) throw new InvalidOperationException( $"unknown record type {hashes[t]:x8}" );
			for ( int i = 0; i < objects[t]; i++, at += 2 )
			{
				int count = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( at ) );
				int length = record * count;
				if ( hashes[t] != BlendState ) database._records[CityHash.Hash64( data.AsSpan( offset, length ), hashes[t] ) & Reference] = new Records( t, offset, record, count );
				if ( hashes[t] == PermutationSet )
					for ( int k = 0; k < count; k++ )
					{
						var guid = new Guid( data.AsSpan( offset + k * record, 16 ) );
						if ( !database._sets.TryGetValue( guid, out var sets ) ) database._sets[guid] = sets = new();
						sets.Add( offset + k * record );
					}
				offset += length;
			}
		}
		if ( offset != size ) throw new InvalidOperationException( $"records end at {offset:x}, not {size:x}" );
		return database;
	}

	/// <summary>The pixel shaders a surface is drawn with, one for each of its permutations that has one.</summary>
	public IEnumerable<PixelShader> PixelShaders( Guid surface )
	{
		if ( !_sets.TryGetValue( surface, out var sets ) ) yield break;
		var seen = new HashSet<ulong>();
		foreach ( int set in sets )
			foreach ( int permutationRef in Each( At( set + 40 ) ) )
				foreach ( int permutation in Each( At( permutationRef ) ) )
					if ( seen.Add( U64( permutation + 24 ) ) && Read( permutation ) is { } shader ) yield return shader;
	}

	PixelShader Read( int permutation )
	{
		PixelShader shader = null;
		Records? vertex = null;
		var textures = new Dictionary<int, ulong>();
		var constants = new List<Constant>();
		foreach ( int instanceRef in Each( At( permutation + 24 ) ) )
			foreach ( int instance in Each( At( instanceRef ) ) )
			{
				var defaults = Defaults( instance );
				foreach ( var value in defaults.Values )
				{
					if ( value is not { } v ) continue;
					if ( shader is null && _types[v.Type] == PixelShaderType && Code( v.Offset + 8 ) is { } pixel ) shader = new PixelShader { Code = pixel };
					if ( _types[v.Type] == VertexShaderType ) vertex ??= v;
				}
				if ( At( instance + 8 ) is { } function ) Bindings( function.Offset, defaults, textures, constants );
			}
		if ( shader is null ) return null;
		if ( vertex is { } drawn )
		{
			const int Index = 8, Format = 12, Stream = 16, Offset = 20, PerInstance = 24;
			shader.Vertex = Code( drawn.Offset + 32 );
			foreach ( int element in Each( At( drawn.Offset + 48 ) ) )
				if ( I32( element + PerInstance ) == 0 ) shader.Layout.Add( (I32( element + Index ), I32( element + Stream ), I32( element + Offset ), ComponentSize( I32( element + Format ) )) );
		}
		foreach ( var (register, key) in textures ) shader.Textures[register] = key;
		shader.Constants.AddRange( constants );
		return shader;
	}

	// Of a DXGI format vertices come in.
	static int ComponentSize( int format ) => format switch { 1 or 2 or 5 or 6 or 16 or 17 or 41 or 42 => 4, >= 28 and <= 32 or 87 => 1, _ => 2 };

	// Compiled code, by a reference to it that its length follows.
	byte[] Code( int reference ) => At( reference ) is { } code ? _data.AsSpan( code.Offset, (int)U64( reference + 8 ) ).ToArray() : null;

	// The parameters an instance of a function takes and what each is when nothing sets it.
	Dictionary<ulong, Records?> Defaults( int instance )
	{
		var result = new Dictionary<ulong, Records?>();
		if ( At( instance + 16 ) is not { } combined ) return result;
		foreach ( int blockRef in Each( At( combined.Offset ) ) )
			foreach ( int block in Each( At( blockRef ) ) )
			{
				var keys = Each( At( block ) ).ToList();
				var values = Each( At( block + 8 ) ).ToList();
				for ( int i = 0; i < keys.Count && i < values.Count; i++ )
				{
					if ( At( keys[i] ) is not { } key ) continue;
					var value = At( values[i] );
					if ( value is { } v && _types[v.Type] == ValueRefType ) value = At( v.Offset );
					result[U64( key.Offset )] = value;
				}
			}
		return result;
	}

	// A function's slots hold what its instructions load and make; its tables are constant buffers put together from
	// them, and its blocks say which registers the shader finds them in.
	void Bindings( int function, Dictionary<ulong, Records?> defaults, Dictionary<int, ulong> textures, List<Constant> constants )
	{
		const int CameraId = 6, ExposureId = 8;
		const ulong TimeKey = 0xa1b1ab5236489250;
		var slots = new Dictionary<int, (Source Source, ulong Key)>();
		var tables = new Dictionary<int, List<Constant>>();
		foreach ( int batchRef in Each( At( function + 8 ) ) )
			foreach ( int batch in Each( At( batchRef ) ) )
			{
				var instructions = Each( At( batch + 8 ) ).ToList();
				switch ( Factory( batch ) )
				{
					case "RvmDirectInputInstructionFactory":
						foreach ( int i in instructions )
						{
							int slot = U16( i + 8 );
							if ( At( i ) is { } view )
								foreach ( int keyRef in Each( At( view.Offset ) ) )
								{
									if ( At( keyRef ) is { } key ) slots[slot] = (U64( key.Offset ) == TimeKey ? Source.Time : Source.Parameter, U64( key.Offset ));
									slot++;
								}
						}
						break;
					case "Dx11RvmTextureConversionInstructionFactory":
						foreach ( int i in instructions )
							foreach ( var (from, to) in Slots( i ).Zip( Slots( i + 8 ) ) )
								if ( slots.TryGetValue( from, out var value ) ) slots[to] = value;
						break;
					case "RvmLegacyInstructionFactory":
						foreach ( int i in instructions )
							slots[U16( i + 14 )] = (I32( i + 16 ) switch
							{
								CameraId => Source.CameraPosition,
								ExposureId => Source.Exposure,
								_ => Source.Engine,
							}, 0);
						break;
					case "VectorSubtractInstructionFactory":
						// A position less the world's render origin, which is the world's own here.
						foreach ( int i in instructions )
							if ( slots.TryGetValue( U16( i + 2 ), out var value ) ) slots[U16( i + 10 )] = value;
						break;
					case "Dx11RvmConstantBufferWriterInstructionFactory":
						foreach ( int i in instructions ) Tables( i, slots, defaults, tables );
						break;
					case "Dx11RvmApplyStateInstructionFactory":
						foreach ( int i in instructions )
							foreach ( int block in Each( At( i ) ) )
							{
								const int Pixel = 1, Buffers = 0, Resources = 1;
								if ( _data[block] != Pixel ) continue;
								int register = U16( block + 2 );
								foreach ( int slot in Slots( block + 8 ) )
								{
									if ( _data[block + 1] == Buffers && tables.TryGetValue( slot, out var table ) ) constants.AddRange( table.Select( c => c with { Buffer = register } ) );
									else if ( _data[block + 1] == Resources && slots.TryGetValue( slot, out var value ) && value.Source == Source.Parameter ) textures[register] = value.Key;
									register++;
								}
							}
						break;
				}
			}
	}

	void Tables( int batch, Dictionary<int, (Source Source, ulong Key)> slots, Dictionary<ulong, Records?> defaults, Dictionary<int, List<Constant>> tables )
	{
		var writes = Each( At( batch + 8 ) ).ToList();
		var groups = Each( At( batch + 16 ) ).ToList();
		foreach ( int table in Each( At( batch ) ) )
		{
			var list = tables[U16( table + 2 )] = new();
			void Write( int from, int to )
			{
				for ( int w = from; w < to && w < writes.Count; w++ )
				{
					if ( U16( writes[w] ) != 0 ) continue;
					var value = slots.GetValueOrDefault( U16( writes[w] + 2 ), (Source: Source.Engine, Key: 0ul) );
					byte[] initial = null;
					if ( value.Source == Source.Parameter && defaults.GetValueOrDefault( value.Key ) is { } d && _types[d.Type] != ZeroType ) initial = _data.AsSpan( d.Offset, d.Size * d.Count ).ToArray();
					list.Add( new Constant( 0, U16( writes[w] + 4 ), U16( writes[w] + 6 ) * 16, value.Source, value.Key, initial ) );
				}
			}
			Write( _data[table + 6], _data[table + 7] );
			for ( int g = _data[table + 4]; g < _data[table + 5] && g < groups.Count; g++ ) Write( _data[groups[g]], _data[groups[g] + 1] );
		}
	}

	string Factory( int batch )
	{
		if ( At( batch ) is not { } instantiated || At( instantiated.Offset ) is not { } type || At( type.Offset + 8 ) is not { } name ) return "";
		return Encoding.ASCII.GetString( _data, name.Offset, name.Count ).TrimEnd( '\0' );
	}

	// The function's own slots a reference lists.
	IEnumerable<int> Slots( int reference ) => Each( At( reference ) ).Select( s => U16( s ) == 0 ? (int)U16( s + 2 ) : -1 );

	Records? At( int reference ) => _records.TryGetValue( U64( reference ) & Reference, out var records ) ? records : null;

	static IEnumerable<int> Each( Records? records )
	{
		if ( records is not { } r ) yield break;
		for ( int i = 0; i < r.Count; i++ ) yield return r.Offset + i * r.Size;
	}

	ulong U64( int at ) => BinaryPrimitives.ReadUInt64LittleEndian( _data.AsSpan( at ) );
	int I32( int at ) => BinaryPrimitives.ReadInt32LittleEndian( _data.AsSpan( at ) );
	ushort U16( int at ) => BinaryPrimitives.ReadUInt16LittleEndian( _data.AsSpan( at ) );

	static uint Hash( string name )
	{
		uint hash = 5381;
		foreach ( char c in name ) hash = (hash * 33) ^ (byte)c;
		return hash;
	}
}
