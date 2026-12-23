using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.IO;

namespace Frostbite.Resources;

/// <summary>
/// A ShaderBlockDepot resource: what each section of a mesh's LODs is drawn with.
/// </summary>
/// <remarks>
/// A table of blocks (place, kind), as many as the resource's meta says. Every block starts with a hash and the place and size of
/// its content. A LOD's block lists its sections', a section's lists what it's drawn with, the second of which lists the blocks
/// of its parameters and of its textures.
/// </remarks>
public sealed class ShaderBlockDepot
{
	public const uint ResType = 0xD8F5DAAF;

	const uint TextureType = 0xad0abfd3, VectorType = 0x0b87fa95;
	const int GuidSize = 16;

	enum BlockKind { Lod = 0, Parameters = 1, List = 2, MeshParameters = 3, SurfaceShaders = 4 }

	sealed record Block( BlockKind Kind, ulong Hash, int[] Blocks, Parameter[] Parameters, Guid[] Shaders );

	public sealed class Parameter
	{
		public ulong Key;
		public uint NameHash;
		public uint TypeHash;
		public byte[] Value;

		public bool IsTexture => TypeHash == TextureType;
		public Guid TextureGuid => IsTexture && Value.Length >= GuidSize ? new Guid( Value.AsSpan( 0, GuidSize ) ) : Guid.Empty;
		public bool IsVector => TypeHash == VectorType && Value.Length >= 16;
		public float[] Vector => IsVector ? new ByteView( Value ).Array( 0, 4, 4, ( v, at ) => v.F32( at ) ) : null;
	}

	readonly Block[] _blocks;
	readonly Block[] _lods;

	ShaderBlockDepot( Block[] blocks )
	{
		_blocks = blocks;
		_lods = blocks.Where( b => b.Kind == BlockKind.Lod ).ToArray();
	}

	public int LodCount => _lods.Length;

	public static ShaderBlockDepot Read( byte[] data, byte[] resMeta )
	{
		int count = new ByteView( resMeta ).I32( 12 );
		return new ShaderBlockDepot( new ByteView( data ).Array( 0, count, 16, ( file, at ) => ReadBlock( file, file.I64( at ), (BlockKind)file.I64( at + 8 ) ) ) );
	}

	static Block ReadBlock( ByteView file, long at, BlockKind kind )
	{
		var block = new Block( kind, file.U64( at ), System.Array.Empty<int>(), System.Array.Empty<Parameter>(), System.Array.Empty<Guid>() );
		long content = file.I64( at + 8 );
		return kind switch
		{
			BlockKind.Lod or BlockKind.List => block with { Blocks = file.Array( content, file.I32( at + 16 ), 4, ( f, p ) => f.I32( p ) ) },
			BlockKind.Parameters or BlockKind.MeshParameters => block with { Parameters = ReadParameters( file, content ) },
			// A shader and a word for each section of the LOD that has the same hash.
			BlockKind.SurfaceShaders => block with { Shaders = file.Array( content, file.I32( at + 16 ), GuidSize + 4, ( f, p ) => f.Guid( p ) ) },
			_ => block,
		};
	}

	// A count, then for each a key, the hash of its type, two halves, a size and its value.
	static Parameter[] ReadParameters( ByteView file, long at )
	{
		const int Header = 20;
		var parameters = new Parameter[file.I32( at )];
		at += 4;
		for ( int i = 0; i < parameters.Length; i++ )
		{
			ulong key = file.U64( at );
			uint type = file.U32( at + 8 );
			// A texture's value is its guid, whatever its size says.
			int size = type == TextureType ? GuidSize : file.I32( at + 16 );
			parameters[i] = new Parameter
			{
				Key = key,
				// The hash of its name is in two: the low half at the top of the key.
				NameHash = (uint)file.U16( at + 14 ) << 16 | (uint)(key >> 48),
				TypeHash = type,
				Value = file.Bytes( at + Header, size ),
			};
			at += Header + size;
		}
		return parameters;
	}

	// A list's block; null where there's none, or it isn't of a kind that's asked for.
	Block Child( Block list, int index, params BlockKind[] kinds ) =>
		list is not null && index < list.Blocks.Length && _blocks[list.Blocks[index]] is { } child && kinds.Contains( child.Kind ) ? child : null;

	IReadOnlyList<Parameter> ParametersOf( int lod, int section, int which )
	{
		var drawn = Child( _lods.ElementAtOrDefault( lod ), section, BlockKind.Lod, BlockKind.List );
		var lists = Child( drawn, 1, BlockKind.Lod, BlockKind.List );
		return Child( lists, which, BlockKind.Parameters, BlockKind.MeshParameters )?.Parameters ?? System.Array.Empty<Parameter>();
	}

	public IReadOnlyList<Parameter> GetParams( int lod, int section ) => ParametersOf( lod, section, 0 );
	public IReadOnlyList<Parameter> GetTextureParams( int lod, int section ) => ParametersOf( lod, section, 1 );

	/// <summary>Every parameter in the depot, whichever block holds it.</summary>
	public IEnumerable<Parameter> AllParameters => _blocks.SelectMany( b => b.Parameters );

	/// <summary>The surface shader a section is drawn with, as its level's render database knows it.</summary>
	public Guid SurfaceShader( int lod, int section ) =>
		_lods.ElementAtOrDefault( lod ) is { } drawn
			? _blocks.FirstOrDefault( b => b.Kind == BlockKind.SurfaceShaders && b.Hash == drawn.Hash )?.Shaders.ElementAtOrDefault( section ) ?? Guid.Empty
			: Guid.Empty;

	/// <summary>The hash names go by: Bernstein's, over the lowercase name, with exclusive or.</summary>
	public static uint HashName( string s )
	{
		uint hash = 5381;
		foreach ( char c in s.ToLowerInvariant() ) hash = (hash * 33) ^ (byte)c;
		return hash;
	}
}
