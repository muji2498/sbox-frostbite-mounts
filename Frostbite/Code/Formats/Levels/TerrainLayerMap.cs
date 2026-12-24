using System;
using System.Collections.Generic;
using System.Linq;

namespace Frostbite.Levels;

/// <summary>
/// Where a terrain's layers are painted, laid out for the GPU: the masks as pages of one picture, the colour laid over the ground as pages
/// of another, and an index that says which of them hold any place in the world.
/// </summary>
public sealed class TerrainLayerMap
{
	/// <summary>A picture of square pages in rows, each repeating <paramref name="Border"/> samples of its neighbours round its edge.</summary>
	public sealed record Atlas( int Width, int Height, int Page, int Border, byte[] Data )
	{
		public int Across => Width / Page;
	}

	// The widest picture a GPU is sure to take.
	const int MaxWidth = 8192;

	// Squares along the side of the index's coarse grid, and of the finer one each of its squares may lead to.
	public const int CoarseBits = 8;

	/// <summary>In a square of the coarse grid: what follows is where its finer grid starts, not its own row of layers.</summary>
	public const uint Finer = 0x80000000;

	/// <summary>
	/// What a square holds of a layer: none of it, all of it, or from <see cref="Paged"/> on its mask's page times 16, plus how many times the
	/// world is halved for the page to cover it. A square of colour is the same: none, or a page.
	/// </summary>
	public const uint None = 0, Full = 1, Paged = 2;

	/// <summary>Set for a square's lowest layer, which is all there is under the others.</summary>
	public const uint Lowest = 0x40000000;

	/// <summary>The square of the world it covers: its least x and z, and its side.</summary>
	public (float X, float Z, float Size) Area { get; private init; }

	/// <summary>The layers there are masks of, in the order each square's row lists them.</summary>
	public byte[] Layers { get; private init; }

	/// <summary>The masks, a byte a sample; null when every layer that's painted is painted whole.</summary>
	public Atlas Masks { get; private set; }

	/// <summary>The colour laid over the ground, DXT1; null where there's none. Its area is its own.</summary>
	public Atlas Colors { get; private set; }
	public (float X, float Z, float Size) ColorArea { get; private init; }

	/// <summary>
	/// The coarse grid, <c>1 &lt;&lt; CoarseBits</c> a side at most, then the finer ones, the rows of layers from <see cref="RowsAt"/>, and
	/// the colour's grid from <see cref="ColorsAt"/>.
	/// </summary>
	public uint[] Index { get; private set; }
	public int CoarseSide { get; private set; }
	public int FineSide { get; private set; }
	public int RowsAt { get; private set; }
	public int ColorsAt { get; private set; }
	public int ColorSide { get; private set; }

	// A layer's place in a square on the way down the tree: what it holds, and whether that goes for the squares below.
	readonly record struct Held( uint Value, bool Finest );

	/// <summary>
	/// The map of the layers <paramref name="drawn"/>, with the colour over them unless it isn't wanted; null where the terrain has no masks
	/// of any.
	/// </summary>
	internal static TerrainLayerMap Read( TerrainTree tree, IEnumerable<byte> drawn, bool withColors = true )
	{
		if ( tree.Masks is null || tree.MasksPerSide is not (1 or 2) ) return null;
		var layers = new SortedSet<byte>();
		int deepest = 0;
		void Walk( TerrainTree.MaskTile tile )
		{
			foreach ( var mask in tile.Masks ) layers.Add( mask.Layer );
			deepest = Math.Max( deepest, tile.Depth );
			foreach ( var child in tile.Children ) Walk( child );
		}
		Walk( tree.Masks );
		layers.IntersectWith( drawn );
		if ( layers.Count == 0 ) return null;

		var map = new TerrainLayerMap { Area = tree.MaskArea, ColorArea = tree.ColorArea, Layers = layers.ToArray() };
		map.ReadMasks( tree, deepest );
		if ( withColors ) map.ReadColors( tree );
		return map;
	}

	void ReadMasks( TerrainTree tree, int deepest )
	{
		var pages = new List<(TerrainTree.MaskTile Tile, TerrainTree.Mask Mask)>();
		var rows = new List<uint>();
		var fine = new List<uint>();

		// How many times a tile's masks halve it: where they do, each is for one of its quadrants, else for all of them.
		int halved = tree.MasksPerSide - 1;
		int bits = deepest + halved, coarseBits = Math.Min( bits, CoarseBits ), fineBits = bits - coarseBits;
		(CoarseSide, FineSide) = (1 << coarseBits, 1 << fineBits);
		var coarse = new uint[CoarseSide * CoarseSide];

		void Fill( int depth, int x, int z, uint row )
		{
			if ( depth <= coarseBits )
			{
				int side = CoarseSide >> depth;
				for ( int j = 0; j < side; j++ ) Array.Fill( coarse, row, (z * side + j) * CoarseSide + x * side, side );
				return;
			}
			int below = depth - coarseBits, at = (z >> below) * CoarseSide + (x >> below);
			if ( (coarse[at] & Finer) == 0 )
			{
				coarse[at] = Finer | (uint)fine.Count;
				fine.AddRange( new uint[FineSide * FineSide] );
			}
			int start = (int)(coarse[at] & ~Finer), part = FineSide >> below, inX = (x & ((1 << below) - 1)) * part, inZ = (z & ((1 << below) - 1)) * part;
			for ( int j = 0; j < part; j++ )
				for ( int i = 0; i < part; i++ ) fine[start + (inZ + j) * FineSide + inX + i] = row;
		}

		void Add( TerrainTree.MaskTile tile, Held[] above )
		{
			var parts = Enumerable.Range( 0, halved == 0 ? 1 : TerrainTree.Quadrants.Length ).Select( _ => above.Select( h => h.Finest ? h : default ).ToArray() ).ToArray();
			foreach ( var mask in tile.Masks )
			{
				int part = Array.IndexOf( TerrainTree.Quadrants, (mask.X, mask.Z) ), layer = Array.BinarySearch( Layers, mask.Layer );
				if ( part < 0 || part >= parts.Length || layer < 0 ) continue;
				uint value = Full;
				if ( !mask.Full )
				{
					value = Paged + (uint)(pages.Count * 16 + tile.Depth + halved);
					pages.Add( (tile, mask) );
				}
				parts[part][layer] = new Held( value, mask.Finest );
			}
			if ( tile.Children.Length == 0 && halved == 0 ) { AddRow( tile.Depth, tile.X, tile.Z, parts[0] ); return; }
			for ( int q = 0; q < TerrainTree.Quadrants.Length; q++ )
			{
				var held = parts[halved * q];
				if ( tile.Children.Length > 0 && !tile.Children[q].Pruned ) Add( tile.Children[q], held );
				else AddRow( tile.Depth + 1, tile.X * 2 + TerrainTree.Quadrants[q].X, tile.Z * 2 + TerrainTree.Quadrants[q].Z, held );
			}
		}
		void AddRow( int depth, int x, int z, Held[] held )
		{
			Fill( depth, x, z, (uint)(rows.Count / Layers.Length) );
			int lowest = Array.FindIndex( held, h => h.Value != None );
			rows.AddRange( held.Select( ( h, k ) => k == lowest ? h.Value | Lowest : h.Value ) );
		}
		Add( tree.Masks, new Held[Layers.Length] );

		// A finer grid starts after the coarse one.
		for ( int i = 0; i < coarse.Length; i++ ) if ( (coarse[i] & Finer) != 0 ) coarse[i] += (uint)coarse.Length;
		RowsAt = coarse.Length + fine.Count;
		Index = coarse.Concat( fine ).Concat( rows ).ToArray();
		if ( pages.Count == 0 ) return;

		int width = tree.MaskWidth, across = Math.Min( MaxWidth / width, pages.Count );
		Masks = new Atlas( across * width, (pages.Count + across - 1) / across * width, width, 1, new byte[across * width * ((pages.Count + across - 1) / across * width)] );
		// A chunk's pages together, to read each once.
		foreach ( var (page, tile, mask) in pages.Select( ( p, i ) => (i, p.Tile, p.Mask) ).OrderBy( p => p.Tile.Chunk ) )
		{
			var samples = tree.Samples( tile, mask );
			if ( samples.IsEmpty ) continue;
			int at = page / across * width * Masks.Width + page % across * width;
			for ( int j = 0; j < width; j++ ) samples.Slice( j * width, width ).CopyTo( Masks.Data.AsSpan( at + j * Masks.Width ) );
		}
	}

	void ReadColors( TerrainTree tree )
	{
		ColorsAt = Index.Length;
		if ( tree.Colors is null ) return;
		var pages = new List<TerrainTree.ColorTile>();
		int deepest = 0;
		void Walk( TerrainTree.ColorTile tile )
		{
			deepest = Math.Max( deepest, tile.Depth );
			foreach ( var child in tile.Children ) Walk( child );
		}
		Walk( tree.Colors );

		ColorSide = 1 << deepest;
		var grid = new uint[ColorSide * ColorSide];
		void Add( TerrainTree.ColorTile tile )
		{
			if ( tile.Children.Length > 0 )
			{
				foreach ( var child in tile.Children ) Add( child );
				return;
			}
			// Colour that changes nothing is left out.
			if ( tree.Blocks( tile ).IsEmpty ) return;
			int side = ColorSide >> tile.Depth;
			for ( int j = 0; j < side; j++ ) Array.Fill( grid, Paged + (uint)(pages.Count * 16 + tile.Depth), (tile.Z * side + j) * ColorSide + tile.X * side, side );
			pages.Add( tile );
		}
		Add( tree.Colors );
		if ( pages.Count == 0 ) { ColorSide = 0; return; }
		Index = Index.Concat( grid ).ToArray();

		const int Block = 8;
		int width = tree.ColorWidth, across = Math.Min( MaxWidth / width, pages.Count ), down = (pages.Count + across - 1) / across, row = width / 4 * Block;
		Colors = new Atlas( across * width, down * width, width, tree.ColorBorder, new byte[across * row * (down * width / 4)] );
		foreach ( var (page, tile) in pages.Select( ( p, i ) => (i, p) ).OrderBy( p => p.p.Chunk ) )
		{
			var blocks = tree.Blocks( tile );
			for ( int j = 0; j < width / 4; j++ )
				blocks.Slice( j * row, row ).CopyTo( Colors.Data.AsSpan( (page / across * (width / 4) + j) * across * row + page % across * row ) );
		}
	}

	/// <summary>
	/// How much of each of <see cref="Layers"/> is painted at a place in the world, as the GPU finds it, and which of them is the lowest there;
	/// -1 for none.
	/// </summary>
	public (float[] Masks, int Lowest) At( float x, float z )
	{
		var masks = new float[Layers.Length];
		At( x, z, masks, out int lowest );
		return (masks, lowest);
	}

	/// <summary>The same into <paramref name="masks"/>; gives a bit for each layer the square there has any of.</summary>
	public uint At( float x, float z, Span<float> masks, out int lowest )
	{
		uint there = 0;
		lowest = -1;
		int row = Row( x, z );
		for ( int k = 0; k < Layers.Length; k++ )
		{
			uint held = Index[row + k];
			if ( (held & Lowest) != 0 ) lowest = k;
			held &= ~Lowest;
			if ( held != None ) there |= 1u << k;
			masks[k] = held < Paged ? held : Sample( held - Paged, (x - Area.X) / Area.Size, (z - Area.Z) / Area.Size );
		}
		return there;
	}

	/// <summary>The colour laid over the ground at a place in the world, that of the nearest sample; grey, which changes nothing, where there's none.</summary>
	public Vector3 ColorAt( float x, float z )
	{
		const int Block = 8;
		var grey = new Vector3( 0.5f, 0.5f, 0.5f );
		float u = (x - ColorArea.X) / ColorArea.Size, v = (z - ColorArea.Z) / ColorArea.Size;
		if ( Colors is null || u < 0 || v < 0 || u >= 1 || v >= 1 ) return grey;
		uint held = Index[ColorsAt + (int)(v * ColorSide) * ColorSide + (int)(u * ColorSide)];
		if ( held < Paged ) return grey;
		int page = (int)((held - Paged) / 16), inner = Colors.Page - 2 * Colors.Border;
		float scale = 1 << (int)((held - Paged) % 16);
		(u, v) = (u * scale, v * scale);
		int atX = page % Colors.Across * Colors.Page + Colors.Border + (int)((u - MathF.Floor( u )) * inner), atY = page / Colors.Across * Colors.Page + Colors.Border + (int)((v - MathF.Floor( v )) * inner);
		return Resources.TextureDecoder.Bc1Texel( Colors.Data, (atY / 4 * (Colors.Width / 4) + atX / 4) * Block, atY % 4 * 4 + atX % 4 );
	}

	int Row( float x, float z )
	{
		int side = CoarseSide * FineSide;
		int Square( float at ) => Math.Clamp( (int)MathF.Floor( at / Area.Size * side ), 0, side - 1 );
		int cellX = Square( x - Area.X ), cellZ = Square( z - Area.Z );
		uint row = Index[cellZ / FineSide * CoarseSide + cellX / FineSide];
		if ( (row & Finer) != 0 ) row = Index[(row & ~Finer) + cellZ % FineSide * FineSide + cellX % FineSide];
		return RowsAt + (int)row * Layers.Length;
	}

	float Sample( uint held, float u, float v )
	{
		int page = (int)(held / 16), inner = Masks.Page - 2 * Masks.Border;
		float scale = 1 << (int)(held % 16);
		(u, v) = (u * scale, v * scale);
		float atX = (u - MathF.Floor( u )) * inner + Masks.Border - 0.5f, atZ = (v - MathF.Floor( v )) * inner + Masks.Border - 0.5f;
		int i = (int)atX, j = (int)atZ, first = page / Masks.Across * Masks.Page * Masks.Width + page % Masks.Across * Masks.Page;
		(atX, atZ) = (atX - i, atZ - j);
		float Texel( int a, int b ) => Masks.Data[first + b * Masks.Width + a] / 255f;
		float low = Texel( i, j ) + (Texel( i + 1, j ) - Texel( i, j )) * atX, high = Texel( i, j + 1 ) + (Texel( i + 1, j + 1 ) - Texel( i, j + 1 )) * atX;
		return low + (high - low) * atZ;
	}
}
