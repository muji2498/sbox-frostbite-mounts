using System;
using System.Collections.Generic;
using System.Linq;

namespace Frostbite.Levels;

/// <summary>
/// The height quadtree of a terrain's streaming tree. Some tiles' heights are in the tree itself, the rest in chunks.
/// </summary>
sealed class TerrainTree
{
	/// <summary>A square of the ground. Its children, if any, are its quadrants in <see cref="Quadrants"/>' order.</summary>
	public sealed class Tile
	{
		public float X, Z, Size;
		public int Depth;
		public bool Holes; // samples of 0 are holes
		public Tile[] Children = Array.Empty<Tile>();

		// Where its heights are: in the chunk, or in the tree without one. -1 if nowhere.
		internal Guid Chunk;
		internal int Offset = -1;
		internal bool Streamed;

		public bool HasHeights => Offset >= 0;
	}

	public static readonly (int X, int Z)[] Quadrants = { (0, 0), (1, 0), (1, 1), (0, 1) };

	const int HeaderSize = 26, HeightTree = 0, LastTree = 0xFF;

	// Offsets in the height tree.
	const int WidthAt = 0, ScaleAt = 16, MinMaxDepthAt = 33, OccluderDepthAt = 37, DensityWidthAt = 41, BorderAt = 73, RootAt = 77;

	readonly AssetDatabase _db;
	readonly byte[] _tree;
	readonly int _minMaxBytes, _tileBytes;
	int _at;
	(Guid Id, byte[] Data) _chunk;

	public Tile Root { get; }
	/// <summary>Samples along a tile's side, and how many of them at each end are its neighbours'.</summary>
	public int Width { get; }
	public int Border { get; }
	/// <summary>Cells along the side of a tile's own square.</summary>
	public int Cells => Width - 2 * Border - 1;
	public float HeightScale { get; }

	public TerrainTree( AssetDatabase db, byte[] tree )
	{
		(_db, _tree) = (db, tree);
		int heights = -1;
		for ( _at = HeaderSize; _tree[_at] != LastTree; _at += 5 + Int( _at + 1 ) )
			if ( _tree[_at] == HeightTree ) heights = _at + 5;
		int streaming = _at + 1;
		if ( heights < 0 ) throw new InvalidOperationException( "the terrain has no heights" );

		Width = Int( heights + WidthAt );
		Border = Int( heights + BorderAt );
		HeightScale = Float( heights + ScaleAt ) / ushort.MaxValue;

		// After a tile's heights come the least and greatest heights of its squares at each of a number of levels, twice, its occluder's at each
		// level, and its density.
		_minMaxBytes = Enumerable.Range( 0, Int( heights + MinMaxDepthAt ) ).Sum( level => 4 << (2 * level) );
		int occluderBytes = Enumerable.Range( 0, Int( heights + OccluderDepthAt ) ).Sum( level => 2 * ((1 << level) + 1) * ((1 << level) + 1) );
		int densityWidth = Int( heights + DensityWidthAt );
		_tileBytes = Width * Width * 2 + _minMaxBytes + occluderBytes + densityWidth * densityWidth;

		_at = heights + RootAt;
		Root = ReadTile( 0 );
		_at = streaming;
		ReadChunks( Root );
	}

	int Int( int at ) => BitConverter.ToInt32( _tree, at );
	float Float( int at ) => BitConverter.ToSingle( _tree, at );
	bool NextFlag() => _tree[_at++] != 0;

	Tile ReadTile( int depth )
	{
		// Its box: the least x, y and z, then the greatest.
		var tile = new Tile { Depth = depth, X = Float( _at ), Z = Float( _at + 8 ), Size = Float( _at + 12 ) - Float( _at ) };
		_at += 24;
		if ( NextFlag() ) return tile; // disabled

		bool pruned = NextFlag(), hasData = NextFlag();
		tile.Holes = NextFlag();
		bool inTree = NextFlag();
		if ( pruned ) _at += _minMaxBytes;
		if ( hasData && inTree )
		{
			tile.Offset = _at;
			_at += _tileBytes;
		}
		tile.Streamed = hasData && !inTree;
		if ( NextFlag() ) tile.Children = Quadrants.Select( _ => ReadTile( depth + 1 ) ).ToArray();
		return tile;
	}

	// The streaming tree covers the same squares, and goes on where the terrain's other trees are deeper: each square's chunk, and for some
	// another with the first four streamed tiles below it.
	void ReadChunks( Tile tile )
	{
		var own = NextChunk();
		if ( NextFlag() )
		{
			var chunk = NextChunk();
			int next = 0;
			if ( tile is not null )
				foreach ( var below in Below( tile ).Where( t => t.Streamed ).Take( Quadrants.Length ) ) Place( below, chunk, next++ );
		}
		if ( tile is { Streamed: true } ) Place( tile, own, 0 );
		_at++; // whether servers keep it
		if ( !NextFlag() ) return;
		for ( int q = 0; q < Quadrants.Length; q++ ) ReadChunks( tile?.Children.ElementAtOrDefault( q ) );
	}

	(Guid Id, int Size) NextChunk()
	{
		var chunk = (new Guid( new ReadOnlySpan<byte>( _tree, _at + 4, 16 ) ), Int( _at ));
		_at += 20;
		return chunk;
	}

	// A chunk holds its tiles' heights first, one tile after another.
	void Place( Tile tile, (Guid Id, int Size) chunk, int index )
	{
		if ( tile.HasHeights || chunk.Size < (index + 1) * _tileBytes || !_db.Chunks.ContainsKey( chunk.Id ) ) return;
		(tile.Chunk, tile.Offset) = (chunk.Id, index * _tileBytes);
	}

	// Every tile under one, the last quadrant's first.
	static IEnumerable<Tile> Below( Tile tile )
	{
		for ( int q = tile.Children.Length - 1; q >= 0; q-- )
		{
			yield return tile.Children[q];
			foreach ( var below in Below( tile.Children[q] ) ) yield return below;
		}
	}

	/// <summary>The heights of a tile's quadrant, in rows along x, its edges included.</summary>
	public float[] Heights( Tile tile, int quadrant )
	{
		var data = tile.Chunk == Guid.Empty ? _tree : ChunkData( tile.Chunk );
		int half = Cells / 2, n = half + 1;
		var heights = new float[n * n];
		int first = Border + Quadrants[quadrant].X * half + (Border + Quadrants[quadrant].Z * half) * Width;
		for ( int j = 0; j < n; j++ )
			for ( int i = 0; i < n; i++ )
				heights[j * n + i] = BitConverter.ToUInt16( data, tile.Offset + (first + j * Width + i) * 2 ) * HeightScale;
		return heights;
	}

	byte[] ChunkData( Guid id )
	{
		if ( _chunk.Id != id ) _chunk = (id, _db.GetChunkData( id ));
		return _chunk.Data;
	}
}
