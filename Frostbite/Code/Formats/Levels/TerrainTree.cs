using System;
using System.Collections.Generic;
using System.Linq;

namespace Frostbite.Levels;

/// <summary>
/// What the generations' streaming trees differ in.
/// </summary>
/// <param name="MaskRootAt">Where the root of the masks is in their tree.</param>
/// <param name="CoverageLevelsAt">Where that tree says at how many levels each mask lists the squares it covers; -1 where each says how long its list is.</param>
/// <param name="ColorFormat">What the colour over the ground says it's stored as when it's DXT1.</param>
public sealed record TerrainTreeLayout( int MaskRootAt = 52, int CoverageLevelsAt = -1, int ColorFormat = 0 );

/// <summary>
/// A terrain's streaming tree: the quadtrees of its heights, of the masks its layers are painted by and of the colour laid over them.
/// Some tiles' samples are in the tree itself, the rest in chunks.
/// </summary>
sealed class TerrainTree
{
	/// <summary>A square of the ground. Its children, if any, are its quadrants in <see cref="Quadrants"/>' order.</summary>
	public sealed class Tile
	{
		public float X, Z, Size;
		public int Depth;
		public bool Holes; // samples of 0 are holes
		public bool Disabled; // quadrant is left out of the terrain
		public Tile[] Children = Array.Empty<Tile>();

		// Where its heights are: in the chunk, or in the tree without one. -1 if nowhere.
		internal Guid Chunk;
		internal int Offset = -1;
		internal bool Streamed;

		public bool HasHeights => Offset >= 0;
	}

	/// <summary>A square of the masks: how much of each layer there is, for those there's any of.</summary>
	public sealed class MaskTile
	{
		public int Depth, X, Z; // its place among the squares of its depth
		public bool Pruned; // drawn from the square above it
		public Mask[] Masks = Array.Empty<Mask>();
		public MaskTile[] Children = Array.Empty<MaskTile>();

		internal Guid Chunk;
		internal int Offset = -1;
		internal bool Streamed;
	}

	/// <summary>
	/// A layer's part of a square, itself one of <see cref="MasksPerSide"/> along each side of it, at <paramref name="X"/> and
	/// <paramref name="Z"/>. One that's <paramref name="Finest"/> goes for the squares below it too, which leave it out; else a square
	/// below without it has none of it. One that's <paramref name="Full"/> covers its part and has no samples.
	/// </summary>
	public readonly record struct Mask( byte Layer, int X, int Z, bool Finest, bool Full, int Samples );

	/// <summary>A square of the colour laid over the ground, block compressed.</summary>
	public sealed class ColorTile
	{
		public int Depth, X, Z;
		public ColorTile[] Children = Array.Empty<ColorTile>();

		internal Guid Chunk;
		internal int Offset = -1;
		internal bool Streamed;
	}

	public static readonly (int X, int Z)[] Quadrants = { (0, 0), (1, 0), (1, 1), (0, 1) };

	public const int HeightTree = 0, MaskTree = 1, ColorTree = 2, MaterialTree = 3;
	const int HeaderSize = 26, LastTree = 0xFF;

	// Offsets in the height tree.
	const int WidthAt = 0, ScaleAt = 16, MinMaxDepthAt = 33, OccluderDepthAt = 37, DensityWidthAt = 41, BorderAt = 73, RootAt = 77;

	// And in the mask and colour trees.
	const int MaskAreaAt = 24, ColorBorderAt = 4, ColorAreaAt = 20, ColorFormatAt = 36, ColorRootAt = 52;

	readonly AssetDatabase _db;
	readonly byte[] _tree;
	readonly int _minMaxBytes, _tileBytes, _coverageBytes = -1;
	int _at;
	(Guid Id, byte[] Data) _chunk;

	public Tile Root { get; }
	/// <summary>Samples along a tile's side, and how many of them at each end are its neighbours'.</summary>
	public int Width { get; }
	public int Border { get; }
	/// <summary>Cells along the side of a tile's own square.</summary>
	public int Cells => Width - 2 * Border - 1;
	public float HeightScale { get; }

	/// <summary>The masks' root, null where the terrain has none, and the samples along a tile's side, one at each end its neighbours'.</summary>
	public MaskTile Masks { get; }
	public int MaskWidth { get; }
	public int MasksPerSide { get; }
	/// <summary>The square of the world the masks cover: its least x and z, and its side.</summary>
	public (float X, float Z, float Size) MaskArea { get; }

	/// <summary>The same of the colour laid over the ground.</summary>
	public ColorTile Colors { get; }
	public int ColorWidth { get; }
	public int ColorBorder { get; }
	public (float X, float Z, float Size) ColorArea { get; }
	int ColorBytes => (ColorWidth + 3) / 4 * ((ColorWidth + 3) / 4) * 8;

	/// <summary>Reads the tree; its masks and colour too when <paramref name="withLayers"/>.</summary>
	public TerrainTree( AssetDatabase db, byte[] tree, bool withLayers = false )
	{
		(_db, _tree) = (db, tree);
		int heights = Find( tree, HeightTree ), masks = withLayers ? Find( tree, MaskTree ) : -1, colors = withLayers ? Find( tree, ColorTree ) : -1;
		int streaming = Find( tree, LastTree );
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
		if ( masks >= 0 )
		{
			MaskWidth = Int( masks );
			MasksPerSide = Int( masks + 4 );
			MaskArea = Area( masks + MaskAreaAt );
			var layout = db.Formats.TerrainTree;
			if ( layout.CoverageLevelsAt >= 0 ) _coverageBytes = (Enumerable.Range( 0, Int( masks + layout.CoverageLevelsAt ) ).Sum( level => 1 << (2 * level) ) + 7) / 8;
			_at = masks + layout.MaskRootAt;
			Masks = ReadMasks( 0, 0, 0 );
		}
		if ( colors >= 0 && Int( colors + ColorFormatAt ) == db.Formats.TerrainTree.ColorFormat )
		{
			ColorWidth = Int( colors );
			ColorBorder = Int( colors + ColorBorderAt );
			ColorArea = Area( colors + ColorAreaAt );
			_at = colors + ColorRootAt;
			Colors = ReadColors( 0, 0, 0 );
		}
		_at = streaming;
		ReadChunks( Root, Masks, Colors );
	}

	/// <summary>
	/// Where one of the quadtrees starts, -1 where there's none of its kind; for <see cref="LastTree"/>, where the streaming tree does.
	/// Each is after its kind, a byte, and its length.
	/// </summary>
	public static int Find( byte[] tree, int kind )
	{
		for ( int at = HeaderSize; ; at += 5 + BitConverter.ToInt32( tree, at + 1 ) )
		{
			if ( tree[at] == LastTree ) return kind == LastTree ? at + 1 : -1;
			if ( tree[at] == kind ) return at + 5;
		}
	}

	(float X, float Z, float Size) Area( int at ) => (Float( at ), Float( at + 4 ), Float( at + 8 ) - Float( at ));

	int Int( int at ) => BitConverter.ToInt32( _tree, at );
	float Float( int at ) => BitConverter.ToSingle( _tree, at );
	bool NextFlag() => _tree[_at++] != 0;

	Tile ReadTile( int depth )
	{
		// Its box: the least x, y and z, then the greatest.
		var tile = new Tile { Depth = depth, X = Float( _at ), Z = Float( _at + 8 ), Size = Float( _at + 12 ) - Float( _at ) };
		_at += 24;
		if ( NextFlag() ) { tile.Disabled = true; return tile; } // disabled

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

	MaskTile ReadMasks( int depth, int x, int z )
	{
		var tile = new MaskTile { Depth = depth, X = x, Z = z, Pruned = NextFlag() };
		int count = BitConverter.ToUInt16( _tree, _at );
		_at += 6;
		tile.Streamed = tile.Pruned || count > 0;
		if ( tile.Pruned || count == 0 ) return tile;

		tile.Masks = new Mask[count];
		int samples = 0;
		for ( int i = 0; i < count; i++ )
		{
			byte layer = _tree[_at];
			// Its box: the least x and z, then the greatest.
			float size = Float( _at + 9 ) - Float( _at + 1 );
			int across = (int)MathF.Round( (Float( _at + 1 ) - MaskArea.X) / size ), along = (int)MathF.Round( (Float( _at + 5 ) - MaskArea.Z) / size );
			_at += 17;
			bool finest = NextFlag(), full = NextFlag();
			tile.Masks[i] = new Mask( layer, across - x * MasksPerSide, along - z * MasksPerSide, finest, full, full ? -1 : samples );
			if ( !full ) samples += MaskWidth * MaskWidth;
			_at += _coverageBytes >= 0 ? _coverageBytes : 2 + BitConverter.ToUInt16( _tree, _at ); // which squares it covers at each level
		}
		if ( NextFlag() )
		{
			tile.Streamed = false;
			tile.Offset = _at;
			_at += samples;
		}
		if ( NextFlag() ) tile.Children = Quadrants.Select( q => ReadMasks( depth + 1, x * 2 + q.X, z * 2 + q.Z ) ).ToArray();
		return tile;
	}

	int BytesOf( MaskTile tile ) => tile.Masks.Count( m => !m.Full ) * MaskWidth * MaskWidth;

	ColorTile ReadColors( int depth, int x, int z )
	{
		var tile = new ColorTile { Depth = depth, X = x, Z = z };
		bool pruned = NextFlag(), hasData = NextFlag();
		if ( !pruned && !hasData ) return tile;
		bool inTree = NextFlag();
		if ( hasData && inTree )
		{
			tile.Offset = _at;
			_at += ColorBytes;
		}
		tile.Streamed = hasData && !inTree;
		if ( NextFlag() ) tile.Children = Quadrants.Select( q => ReadColors( depth + 1, x * 2 + q.X, z * 2 + q.Z ) ).ToArray();
		return tile;
	}

	// The streaming tree covers the same squares as the others, and goes on as far as the deepest: each square's chunk, and for some another
	// with the first four streamed tiles below it. A chunk holds its tiles' heights first, one tile after another, then masks, then colours.
	void ReadChunks( Tile tile, MaskTile mask, ColorTile color )
	{
		var own = NextChunk();
		if ( NextFlag() )
		{
			var chunk = NextChunk();
			Place( chunk, Below( tile, t => t.Children, t => t.Streamed ), Below( mask, t => t.Children, t => t.Streamed ), Below( color, t => t.Children, t => t.Streamed ) );
		}
		Place( own, tile is { Streamed: true } ? new[] { tile } : Array.Empty<Tile>(), mask is { Streamed: true } ? new[] { mask } : Array.Empty<MaskTile>(),
			color is { Streamed: true } ? new[] { color } : Array.Empty<ColorTile>() );
		_at++; // whether servers keep it
		if ( !NextFlag() ) return;
		for ( int q = 0; q < Quadrants.Length; q++ )
			ReadChunks( tile?.Children.ElementAtOrDefault( q ), mask?.Children.ElementAtOrDefault( q ), color?.Children.ElementAtOrDefault( q ) );
	}

	(Guid Id, int Size) NextChunk()
	{
		var chunk = (new Guid( new ReadOnlySpan<byte>( _tree, _at + 4, 16 ) ), Int( _at ));
		_at += 20;
		return chunk;
	}

	void Place( (Guid Id, int Size) chunk, IReadOnlyList<Tile> heights, IReadOnlyList<MaskTile> masks, IReadOnlyList<ColorTile> colors )
	{
		if ( chunk.Size == 0 || !_db.Chunks.ContainsKey( chunk.Id ) ) return;
		int at = 0;
		bool Fits( bool placed, int bytes ) => !placed && at + bytes <= chunk.Size;
		foreach ( var tile in heights )
		{
			if ( Fits( tile.HasHeights, _tileBytes ) ) (tile.Chunk, tile.Offset) = (chunk.Id, at);
			at += _tileBytes;
		}
		foreach ( var tile in masks )
		{
			if ( Fits( tile.Offset >= 0, BytesOf( tile ) ) ) (tile.Chunk, tile.Offset) = (chunk.Id, at);
			at += BytesOf( tile );
		}
		foreach ( var tile in colors )
		{
			if ( Fits( tile.Offset >= 0, ColorBytes ) ) (tile.Chunk, tile.Offset) = (chunk.Id, at);
			at += ColorBytes;
		}
	}

	// The first four tiles under one that are streamed, the last quadrant's first.
	static List<T> Below<T>( T tile, Func<T, T[]> children, Func<T, bool> streamed ) where T : class
	{
		var found = new List<T>();
		void Add( T under )
		{
			var own = children( under );
			for ( int q = own.Length - 1; q >= 0 && found.Count < Quadrants.Length; q-- )
			{
				if ( streamed( own[q] ) ) found.Add( own[q] );
				Add( own[q] );
			}
		}
		if ( tile is not null ) Add( tile );
		return found.Take( Quadrants.Length ).ToList();
	}

	/// <summary>A tile's samples of one of its masks that isn't full, in rows along x; empty when they're nowhere.</summary>
	public ReadOnlySpan<byte> Samples( MaskTile tile, Mask mask ) =>
		tile.Offset < 0 ? default : Data( tile.Chunk ).AsSpan( tile.Offset + mask.Samples, MaskWidth * MaskWidth );

	/// <summary>A tile of colour's blocks; empty when they're nowhere.</summary>
	public ReadOnlySpan<byte> Blocks( ColorTile tile ) => tile.Offset < 0 ? default : Data( tile.Chunk ).AsSpan( tile.Offset, ColorBytes );

	byte[] Data( Guid chunk ) => chunk == Guid.Empty ? _tree : ChunkData( chunk );

	/// <summary>The heights of a tile's quadrant, in rows along x, its edges included.</summary>
	public float[] Heights( Tile tile, int quadrant )
	{
		var data = Data( tile.Chunk );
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
