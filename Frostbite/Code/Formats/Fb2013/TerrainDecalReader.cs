using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Dxbc;
using Frostbite.IO;
using Frostbite.Levels;

namespace Frostbite.Fb2013;

/// <summary>
/// A terrain's decals as this generation keeps them, in a resource beside the terrain: three sets of blocks, each block the
/// triangles one shader draws. Based on Rime's terrain decal reader.
/// </summary>
public class TerrainDecalReader : ITerrainDecalReader
{
	// How many more shaders a block names than the three read here.
	protected virtual int MoreShaders => 0;

	// Whether the places of the water's vertices are whole floats, as the others' are.
	protected virtual bool WaterInFull => false;

	const uint ResType = 0x15E1F32E;

	// What the elements of its vertices are stored as (DXGI's formats), in the order their semantics are numbered in, and
	// what each is. A flat vertex has the world's x and z alone.
	const int Float4 = 2, Float3 = 6, Half4 = 10, Float2 = 16, Half2 = 34;
	static readonly VertexUse[] Plain = { VertexUse.World, VertexUse.Uv0, VertexUse.Color }, Framed = { VertexUse.World, VertexUse.Normal, VertexUse.Tangent, VertexUse.Uv0, VertexUse.Color };
	static readonly (int[] Formats, IReadOnlyDictionary<(int, int), (VertexUse, int)> Uses)[] Layouts =
	{
		(new[] { Float4, Half4 }, FlatUses()),
		(new[] { Float3, Float2, Half4 }, Uses( Plain, false )),
		(new[] { Float2, Half4, Half4, Float2, Half4 }, Uses( Framed, true )),
		(new[] { Float3, Half4, Half4, Float2, Half4 }, Uses( Framed, false )),
		(new[] { Half4, Half4, Half4, Half2, Half4 }, Uses( Framed, false )),
		(new[] { Float3, Half4, Half4, Half2, Half4 }, Uses( Framed, false )),
	};

	static Dictionary<(int, int), (VertexUse, int)> Uses( VertexUse[] elements, bool flat )
	{
		var uses = new Dictionary<(int, int), (VertexUse, int)>();
		for ( int i = 0; i < elements.Length; i++ )
			for ( int c = 0; c < 4; c++ ) uses[(i, c)] = (elements[i], c);
		if ( flat ) uses[(0, 1)] = (VertexUse.World, 2);
		return uses;
	}

	// Its place and its UV in one element.
	static Dictionary<(int, int), (VertexUse, int)> FlatUses() => new()
	{
		[(0, 0)] = (VertexUse.World, 0), [(0, 1)] = (VertexUse.World, 2), [(0, 2)] = (VertexUse.Uv0, 0), [(0, 3)] = (VertexUse.Uv0, 1),
		[(1, 0)] = (VertexUse.Color, 0), [(1, 1)] = (VertexUse.Color, 1), [(1, 2)] = (VertexUse.Color, 2), [(1, 3)] = (VertexUse.Color, 3),
	};

	enum Set { Flat, Near, Water }

	public TerrainDecals Read( AssetDatabase db, string terrainName )
	{
		if ( Resource( db, terrainName ) is not { } res ) return null;
		var data = new DataReader( db.GetResData( res ) );
		float reach = data.ReadSingle();
		// Where the flat set starts, the pages it's drawn into and whether breaking the ground clears it.
		data.Position += 2 * sizeof( float ) + sizeof( byte );
		var sets = new[] { Set.Flat, Set.Near, Set.Water }.Select( set => ReadSet( data, set ) ).ToArray();
		return new TerrainDecals( sets[(int)Set.Near], sets[(int)Set.Flat], sets[(int)Set.Water], reach );
	}

	// It's named for its terrain, but for a terrain whose resources kept the name of the one it was copied from.
	static ResAssetInfo Resource( AssetDatabase db, string terrainName )
	{
		if ( db.Res.TryGetValue( terrainName + ".decals", out var res ) ) return res.ResType == ResType ? res : null;
		return db.Res.Values.FirstOrDefault( r => r.ResType == ResType && r.Name.StartsWith( terrainName, StringComparison.OrdinalIgnoreCase ) );
	}

	sealed record Block( string Shader, string Scatter, int FirstIndex, int Triangles, int VerticesAt, int VertexBytes, bool HasFrame );

	List<TerrainDecal> ReadSet( DataReader data, Set set )
	{
		var decals = new List<TerrainDecal>();
		int count = data.ReadInt32();
		if ( count == 0 ) return decals;
		var blocks = new List<Block>( count );
		for ( int i = 0; i < count; i++ )
		{
			var shader = data.ReadNullTerminatedString();
			data.ReadNullTerminatedString(); // the shader that only lays down its depth
			var scatter = data.ReadNullTerminatedString();
			for ( int more = 0; more < MoreShaders; more++ ) data.ReadNullTerminatedString();
			int firstIndex = data.ReadInt32(), triangles = data.ReadInt32();
			// Its bounds, those of the squares of the ground it's in, and how far it's drawn.
			data.Position += 13 * sizeof( float );
			blocks.Add( new Block( shader, scatter, firstIndex, triangles, data.ReadInt32(), data.ReadInt32(), data.ReadBool() ) );
		}
		int vertexBytes = data.ReadInt32(), indexBytes = data.ReadInt32();
		int vertices = data.Position, indices = vertices + vertexBytes;
		data.Position = indices + indexBytes;

		foreach ( var block in blocks )
		{
			int stride = Stride( set, block.HasFrame );
			var made = new TerrainDecalVertex[block.VertexBytes / stride];
			for ( int i = 0; i < made.Length; i++ ) made[i] = ReadVertex( data.Buffer, vertices + block.VerticesAt + i * stride, set, block.HasFrame );
			var drawn = new int[block.Triangles * 3];
			Buffer.BlockCopy( data.Buffer, indices + block.FirstIndex * sizeof( int ), drawn, 0, drawn.Length * sizeof( int ) );
			decals.Add( new TerrainDecal( block.Shader, block.Scatter, made, drawn ) );
		}
		return decals;
	}

	int Stride( Set set, bool frame ) => set switch { Set.Water => WaterInFull ? 40 : 36, Set.Near => frame ? 44 : 28, _ => frame ? 40 : 24 };

	TerrainDecalVertex ReadVertex( byte[] data, int at, Set set, bool frame )
	{
		float Single( int o ) => BitConverter.ToSingle( data, at + o );
		float Half( int o ) => DataReader.HalfToFloat( BitConverter.ToUInt16( data, at + o ) );
		Vector3 Halves( int o ) => new( Half( o ), Half( o + 2 ), Half( o + 4 ) );
		Vector4 Mask( int o ) => new( Half( o ), Half( o + 2 ), Half( o + 4 ), Half( o + 6 ) );

		Vector3 Singles() => new( Single( 0 ), Single( 4 ), Single( 8 ) );

		var up = new Vector3( 0, 1, 0 );
		var along = new Vector3( 1, 0, 0 );
		return set switch
		{
			Set.Water when WaterInFull => new( Singles(), Halves( 12 ), Halves( 20 ), new( Half( 28 ), Half( 30 ) ), Mask( 32 ) ),
			Set.Water => new( Halves( 0 ), Halves( 8 ), Halves( 16 ), new( Half( 24 ), Half( 26 ) ), Mask( 28 ) ),
			Set.Near when frame => new( Singles(), Halves( 12 ), Halves( 20 ), new( Single( 28 ), Single( 32 ) ), Mask( 36 ) ),
			Set.Near => new( Singles(), up, along, new( Single( 12 ), Single( 16 ) ), Mask( 20 ) ),
			_ when frame => new( new( Single( 0 ), 0, Single( 4 ) ), Halves( 8 ), Halves( 16 ), new( Single( 24 ), Single( 28 ) ), Mask( 32 ) ),
			_ => new( new( Single( 0 ), 0, Single( 4 ) ), up, along, new( Single( 8 ), Single( 12 ) ), Mask( 16 ) ),
		};
	}

	/// <summary>
	/// What a decal's vertex shader passes on to the pixel shader it fills; null for a shader of anything else's.
	/// </summary>
	internal static SurfaceInputs Inputs( byte[] data, int shaderAt )
	{
		// The layout of its vertices follows it: 12 bytes, a signature with its size, then the elements.
		const int SignatureSizeAt = 12, SignatureAt = 16, ElementSize = 24, FormatAt = 4;
		var shader = new ByteView( data );
		int size = Sm4Shader.SizeOf( data, shaderAt ), after = shaderAt + size;
		if ( after + SignatureAt > data.Length ) return null;
		int layout = after + SignatureAt + shader.I32( after + SignatureSizeAt );
		if ( layout < 0 || layout + sizeof( int ) > data.Length ) return null;
		int count = shader.I32( layout );
		if ( count < 2 || count > Framed.Length || layout + sizeof( int ) + count * ElementSize > data.Length ) return null;
		var formats = Enumerable.Range( 0, count ).Select( i => shader.I32( layout + sizeof( int ) + i * ElementSize + FormatAt ) ).ToArray();
		if ( Layouts.FirstOrDefault( l => l.Formats.SequenceEqual( formats ) ).Uses is not { } uses ) return null;
		if ( Sm4Shader.Peek( data, shaderAt ) is not { } peek || peek.Inputs.Any( i => i.SystemValue == 0 && i.Name != "TEXCOORD" ) ) return null;
		return SurfaceInputs.Read( data.AsSpan( shaderAt, size ).ToArray(), uses );
	}
}
