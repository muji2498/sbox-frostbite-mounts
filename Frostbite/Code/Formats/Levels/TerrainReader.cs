using System;
using System.Collections.Generic;
using System.Linq;

namespace Frostbite.Levels;

public readonly record struct TerrainSurface( string Color, string Normal, string SteepColor, string SteepNormal,
	Vector3? Tint = null, float DetailMean = 1, Vector3? Plain = null );

/// <summary>A square of heights. With <paramref name="Holes"/>, its samples of 0 are holes in the ground.</summary>
public sealed record TerrainPatch( float X, float Z, float Size, int Samples, float[] Heights, int Depth, bool Holes );

/// <summary>
/// A terrain's heightfield, from its streaming tree.
/// </summary>
public static class TerrainReader
{
	// Tile widths: 2^k cells plus the 5 border samples.
	static readonly int[] Widths = { 133, 69 };

	// The base maps' tiles with their masks are padded to this; other widths find their pack stride from the data.
	const int PaddedTile133 = 37759;

	sealed class Tile
	{
		public ushort[] H;
		public int W;
		public int N => W - 5;
		public int Half => (W - 5) / 2;
		public bool Flat;
		public Tile PackParent;
		public int PackQuadrant;
		public bool Placed;
		public int Level;
		public long X, Z;
		public int Value( int x, int y ) => H[y * W + x];
	}

	// The finest heights available everywhere, as 65 x 65 patches.
	public static List<TerrainPatch> Read( AssetDatabase db, string terrainName, float worldSize ) => Read( db, terrainName, worldSize, out _ );

	public static List<TerrainPatch> Read( AssetDatabase db, string terrainName, float worldSize, out string report )
	{
		var terrain = db.GetPartition( terrainName )?.Root;
		if ( terrain?.Type != "TerrainData" ) throw new InvalidOperationException( $"{terrainName} isn't terrain" );
		if ( terrain["TerrainStreamingTreeResource"] is not ulong rid || !db.ResByRid.TryGetValue( rid, out var res ) )
			throw new InvalidOperationException( $"{terrainName}: no streaming tree" );

		var tree = db.GetResData( res );
		float heightScale = BitConverter.ToSingle( tree, 0x2F ) / 65536f;
		if ( !(heightScale > 0 && heightScale < 1) ) heightScale = 1f / 64f;
		// The tile width isn't recorded: place the tiles at each width and keep whichever fits.
		var chunks = ReadChunks( db, tree );
		// No payload chunks: the tiles are in the tree.
		if ( chunks.Count == 0 && InlineTiles( tree, heightScale ) is { Count: > 0 } inline )
		{
			report = $"{inline.Count} tiles in the tree";
			return InlinePatches( inline );
		}
		List<Tile> tiles = new(), placed = new();
		int width = 0;
		foreach ( int w in Widths )
		{
			var candidate = ReadTiles( chunks, w );
			var group = Place( candidate );
			if ( group.Count <= placed.Count ) continue;
			(tiles, placed, width) = (candidate, group, w);
		}
		report = $"{tiles.Count} tiles of {width}";
		if ( placed.Count == 0 ) return new();

		// One tile per cell: a pack and a single can hold the same node.
		var cells = new Dictionary<(int, long, long), Tile>();
		foreach ( var t in placed ) cells.TryAdd( (t.Level, t.X, t.Z), t );

		// Tile (L, x, z) spans [x, x + 1) / 2^(L - top).
		int top = cells.Keys.Min( k => k.Item1 );
		double minX = double.MaxValue, minZ = double.MaxValue, maxX = double.MinValue, maxZ = double.MinValue;
		foreach ( var (level, x, z) in cells.Keys )
		{
			double f = Math.Pow( 0.5, level - top );
			minX = Math.Min( minX, x * f ); maxX = Math.Max( maxX, (x + 1) * f );
			minZ = Math.Min( minZ, z * f ); maxZ = Math.Max( maxZ, (z + 1) * f );
		}
		double extent = Math.Max( maxX - minX, maxZ - minZ );
		double topSize = worldSize / extent;
		// From the tree's bounds when it has them, else spanning the world from its corner.
		double startX = -worldSize / 2, startZ = -worldSize / 2;
		if ( Bounds( tree ) is { } bounds )
		{
			topSize = bounds.TopSize;
			startX = bounds.CentreX - extent * topSize / 2;
			startZ = bounds.CentreZ - extent * topSize / 2;
		}
		report += $", {placed.Count} placed, {cells.Count} cells, top level {extent}x{extent} tiles of {topSize} m";

		var patches = new List<TerrainPatch>();
		foreach ( var ((level, x, z), tile) in cells )
		{
			double size = topSize * Math.Pow( 0.5, level - top );
			double ox = startX + (x * Math.Pow( 0.5, level - top ) - minX) * topSize;
			double oz = startZ + (z * Math.Pow( 0.5, level - top ) - minZ) * topSize;
			for ( int q = 0; q < 4; q++ )
			{
				var (cx, cy) = Corner( q, tile.Half );
				if ( cells.ContainsKey( (level + 1, x * 2 + cx / tile.Half, z * 2 + cy / tile.Half) ) ) continue;
				patches.Add( Quadrant( tile, q, (float)ox, (float)oz, (float)size, level - top, heightScale ) );
			}
		}
		return patches;
	}

	// The terrain's ground textures. Layers are blended per tile by masks this doesn't read, so it picks the two that cover the most.
	public static TerrainSurface SurfaceTextures( AssetDatabase db, string terrainName, string levelName )
	{
		var terrain = db.GetPartition( terrainName )?.Root;
		if ( terrain?["TerrainLayerCombinationsResource"] is not ulong rid || !db.ResByRid.TryGetValue( rid, out var res ) ) return default;
		db.Formats.Materials.LoadShaders( db, levelName );

		var text = System.Text.Encoding.ASCII.GetString( db.GetResData( res ) );
		var uses = new Dictionary<string, int>();
		foreach ( System.Text.RegularExpressions.Match name in System.Text.RegularExpressions.Regex.Matches( text, @"[ -~]{8,}" ) )
			foreach ( var texture in db.Formats.Materials.ShaderTextures( db, name.Value ) )
				uses[texture] = uses.TryGetValue( texture, out var n ) ? n + 1 : 1;
		if ( uses.Count == 0 ) uses = db.Formats.Materials.TerrainTextures( db, terrainName );
		if ( uses.Count == 0 ) return default;

		static bool IsColor( string t ) => Suffix( t ) is "d" or "c" or "cs" or "diffuse";
		static bool IsNormal( string t ) => Suffix( t ) is "n" or "nm" or "nrs" or "ns";
		static string Suffix( string t ) => t.LastIndexOf( '_' ) is int u and > 0 ? t[(u + 1)..].ToLowerInvariant() : "";
		static string Stem( string t ) => t.LastIndexOf( '_' ) is int u and > 0 ? t[..u] : t;
		static string File( string t ) => t[(t.LastIndexOf( '/' ) + 1)..];
		static bool Usable( string t ) => !t.Contains( "distan" ) && !t.Contains( "backdrop" ) && !t.Contains( "mask" )
			&& !t.Contains( "caustic" ) && !t.Contains( "debris" ) && !t.Contains( "flowmap" );
		static bool Steep( string t ) => File( t ) is var f && (f.Contains( "cliff" ) || f.Contains( "rock" ));

		string NormalOf( string color ) => uses.Keys.Where( t => IsNormal( t ) && Stem( t ) == Stem( color ) ).OrderByDescending( t => uses[t] ).FirstOrDefault();
		int Score( string color ) => Math.Max( uses[color], NormalOf( color ) is { } n ? uses[n] : 0 );

		// A "_d" that's really data would paint the ground: only ordinary colour maps and known packed detail are drawn.
		var looks = new Dictionary<string, bool>();
		// Ground is earth, rock, snow or ice, never blue-led; an "rgb" map is a mask.
		bool Drawable( string t ) => looks.TryGetValue( t, out var ok ) ? ok : looks[t] = !File( t ).Contains( "rgb" ) && (Mean( db, t ) is not { } m
			|| Packed( db, t ) is not null
			|| (Math.Max( m.R, Math.Max( m.G, m.B ) ) - Math.Min( m.R, Math.Min( m.G, m.B ) ) < 0.35f && !(m.B > Math.Max( m.R, m.G ) + 0.03f && m.B - Math.Min( m.R, m.G ) > 0.12f)));
		var colors = uses.Keys.Where( t => IsColor( t ) && Usable( t ) ).OrderByDescending( Score ).ThenBy( t => t ).Where( Drawable ).ToList();
		// Ground drawn by its normals alone is plain snow: its colour is the shader's, not a map's.
		var plainNormal = uses.Keys.Where( IsNormal ).OrderByDescending( t => uses[t] ).FirstOrDefault();
		if ( !colors.Any( t => !Steep( t ) ) && plainNormal is not null && File( plainNormal ).Contains( "snow" ) && Usable( plainNormal ) )
		{
			var rock = colors.FirstOrDefault( Steep );
			return new TerrainSurface( null, plainNormal, rock, rock is null ? null : NormalOf( rock ), Plain: SnowColour );
		}
		var ground = colors.FirstOrDefault( t => !Steep( t ) ) ?? colors.FirstOrDefault()
			?? uses.Keys.Where( IsColor ).OrderByDescending( t => uses[t] ).FirstOrDefault();
		var steep = colors.FirstOrDefault( t => Steep( t ) && t != ground );
		var surface = new TerrainSurface( ground, ground is null ? null : NormalOf( ground ), steep, steep is null ? null : NormalOf( steep ) );

		// Packed detail takes the hue of its family's plain colour map, else the best plain one the terrain samples.
		if ( ground is not null && Packed( db, ground ) is { } detail )
		{
			var family = System.Text.RegularExpressions.Regex.Match( File( ground ), @"^(?:t_)?([a-z]+)" ).Groups[1].Value;
			var folder = ground[..(ground.LastIndexOf( '/' ) + 1)];
			var tint = db.Res.Keys
				.Where( t => t.StartsWith( folder ) && File( t ) is var f && (f.StartsWith( $"t_{family}" ) || f.StartsWith( family )) && IsColor( t ) && Usable( t ) )
				.OrderBy( t => t ).Select( t => Plain( db, t ) ).FirstOrDefault( m => m is not null )
				?? colors.Where( t => !Steep( t ) ).Select( t => Plain( db, t ) ).FirstOrDefault( m => m is not null );
			if ( tint is { } c ) surface = surface with { Tint = c, DetailMean = Math.Max( 0.05f, detail.R ) };
		}
		return surface;
	}

	// Fresh snow's albedo, in sRGB.
	static readonly Vector3 SnowColour = new( 0.88f, 0.9f, 0.93f );

	// A colour map's mean if it's packed detail (blue empty, red and green carrying it), else null.
	static (float R, float G, float B)? Packed( AssetDatabase db, string name ) =>
		Mean( db, name ) is { } m && m.B < 0.25f && m.R > 0.35f && m.G > 0.35f ? m : null;

	static Vector3? Plain( AssetDatabase db, string name ) =>
		Mean( db, name ) is { } m && !(m.B < 0.25f && m.R > 0.35f && m.G > 0.35f) && Math.Max( m.R, Math.Max( m.G, m.B ) ) - Math.Min( m.R, Math.Min( m.G, m.B ) ) < 0.3f
			? new Vector3( m.R, m.G, m.B ) : null;

	static (float R, float G, float B)? Mean( AssetDatabase db, string name )
	{
		if ( !db.Res.TryGetValue( name, out var res ) ) return null;
		try
		{
			var header = db.ReadTexture( res );
			return Frostbite.Resources.TextureStats.Mean( header, db.GetChunkData( header.ChunkId ) );
		}
		catch ( Exception ) { return null; }
	}

	// The biggest group of linked tiles; lone tiles are other data, or unreachable.
	static List<Tile> Place( List<Tile> tiles )
	{
		if ( tiles.Count == 0 ) return new();
		var links = Links( tiles );
		List<Tile> placed = new();
		foreach ( var start in tiles.Where( t => links.ContainsKey( t ) ) )
		{
			if ( start.Placed ) continue;
			var group = Walk( start, links );
			if ( group.Count > placed.Count ) placed = group;
		}
		foreach ( var t in tiles ) t.Placed = false;
		foreach ( var t in placed ) t.Placed = true;
		return placed;
	}

	static List<Tile> Walk( Tile start, Dictionary<Tile, List<(Tile, int, int, int)>> links )
	{
		start.Placed = true;
		start.Level = 0; start.X = 0; start.Z = 0;
		var group = new List<Tile> { start };
		var queue = new Queue<Tile>();
		queue.Enqueue( start );
		while ( queue.Count > 0 )
		{
			var tile = queue.Dequeue();
			foreach ( var (other, level, x, z) in links[tile] )
			{
				if ( other.Placed ) continue;
				other.Level = tile.Level + level;
				other.X = level switch { 1 => tile.X * 2 + x, -1 => (tile.X - x) / 2, _ => tile.X + x };
				other.Z = level switch { 1 => tile.Z * 2 + z, -1 => (tile.Z - z) / 2, _ => tile.Z + z };
				other.Placed = true;
				group.Add( other );
				queue.Enqueue( other );
			}
		}
		return group;
	}

	// Quadrant q of a tile: 0 low x low z, 1 high x low z, 2 high x high z, 3 low x high z.
	static (int X, int Y) Corner( int q, int half ) => q switch { 0 => (0, 0), 1 => (half, 0), 2 => (half, half), _ => (0, half) };

	// Each tile's neighbours as (tile, level step, x, z): +1 a child in quadrant (x, z), -1 the parent, 0 a neighbour at cell offset (x, z).
	static Dictionary<Tile, List<(Tile, int, int, int)>> Links( List<Tile> tiles )
	{
		var links = new Dictionary<Tile, List<(Tile, int, int, int)>>();
		void Add( Tile a, Tile b, int level, int x, int z )
		{
			(links.TryGetValue( a, out var la ) ? la : links[a] = new()).Add( (b, level, x, z) );
			(links.TryGetValue( b, out var lb ) ? lb : links[b] = new()).Add( (a, -level, level == 0 ? -x : x, level == 0 ? -z : z) );
		}

		// Packs: the four children of the tile before them.
		foreach ( var t in tiles.Where( t => t.PackParent is not null ) )
		{
			var (cx, cy) = Corner( t.PackQuadrant, t.Half );
			Add( t.PackParent, t, 1, cx / t.Half, cy / t.Half );
		}

		// Parents: a child's every second sample is its parent's quadrant.
		var quadrants = new Dictionary<ulong, List<(Tile, int)>>();
		foreach ( var t in tiles.Where( t => !t.Flat ) )
			for ( int q = 0; q < 4; q++ )
			{
				var (cx, cy) = Corner( q, t.Half );
				ulong h = Hash( t, 2 + cx, 2 + cy, 1 );
				(quadrants.TryGetValue( h, out var l ) ? l : quadrants[h] = new()).Add( (t, q) );
			}
		foreach ( var child in tiles.Where( t => !t.Flat && t.PackParent is null ) )
		{
			if ( !quadrants.TryGetValue( Hash( child, 2, 2, 2 ), out var candidates ) ) continue;
			var found = candidates.Where( c => c.Item1 != child && Matches( c.Item1, child, c.Item2 ) ).ToList();
			if ( found.Count != 1 ) continue;
			var (cx, cy) = Corner( found[0].Item2, child.Half );
			Add( found[0].Item1, child, 1, cx / child.Half, cy / child.Half );
		}

		// Neighbours: the last 5 columns (rows) of one are the first 5 of the next.
		foreach ( bool alongX in new[] { true, false } )
		{
			var starts = new Dictionary<ulong, List<Tile>>();
			foreach ( var t in tiles.Where( t => !t.Flat ) )
			{
				ulong h = SeamHash( t, 0, alongX );
				(starts.TryGetValue( h, out var l ) ? l : starts[h] = new()).Add( t );
			}
			foreach ( var t in tiles.Where( t => !t.Flat ) )
			{
				if ( !starts.TryGetValue( SeamHash( t, t.N, alongX ), out var next ) ) continue;
				var found = next.Where( n => n != t && Seam( t, n, alongX ) ).ToList();
				if ( found.Count == 1 ) Add( t, found[0], 0, alongX ? 1 : 0, alongX ? 0 : 1 );
			}
		}
		return links;
	}

	static ulong Hash( Tile t, int x0, int y0, int step )
	{
		ulong h = 14695981039346656037;
		for ( int j = 0; j <= t.Half; j += 2 )
			for ( int i = 0; i <= t.Half; i += 2 )
				h = (h ^ (ulong)t.Value( x0 + i * step, y0 + j * step )) * 1099511628211;
		return h;
	}

	static ulong SeamHash( Tile t, int at, bool alongX )
	{
		ulong h = 14695981039346656037;
		for ( int a = 0; a < t.W; a++ )
			for ( int k = 0; k < 5; k++ )
				h = (h ^ (ulong)(alongX ? t.Value( at + k, a ) : t.Value( a, at + k ))) * 1099511628211;
		return h;
	}

	static bool Seam( Tile a, Tile b, bool alongX )
	{
		if ( a.W != b.W ) return false;
		for ( int i = 0; i < a.W; i++ )
			for ( int k = 0; k < 5; k++ )
				if ( alongX ? a.Value( a.N + k, i ) != b.Value( k, i ) : a.Value( i, a.N + k ) != b.Value( i, k ) ) return false;
		return true;
	}

	static bool Matches( Tile parent, Tile child, int q )
	{
		if ( parent.W != child.W ) return false;
		var (cx, cy) = Corner( q, child.Half );
		for ( int j = 0; j <= child.Half; j += 2 )
			for ( int i = 0; i <= child.Half; i += 2 )
				if ( parent.Value( 2 + cx + i, 2 + cy + j ) != child.Value( 2 + i * 2, 2 + j * 2 ) ) return false;
		return true;
	}

	static TerrainPatch Quadrant( Tile tile, int q, float x, float z, float size, int depth, float heightScale )
	{
		int n = tile.Half + 1;
		var (cx, cy) = Corner( q, tile.Half );
		var heights = new float[n * n];
		for ( int j = 0; j < n; j++ )
			for ( int i = 0; i < n; i++ )
				heights[j * n + i] = tile.Value( 2 + cx + i, 2 + cy + j ) * heightScale;
		float half = size / 2;
		return new TerrainPatch( x + (cx == 0 ? 0 : half), z + (cy == 0 ? 0 : half), half, n, heights, depth, HasHoles( heights ) );
	}

	// These tiles don't say whether they have holes: samples of 0 are holes where the rest of the ground is well above it.
	static bool HasHoles( float[] heights )
	{
		float ground = float.MaxValue;
		foreach ( float h in heights )
			if ( h > 0 ) ground = MathF.Min( ground, h );
		return ground >= 20 && heights.Contains( 0 );
	}

	// Tiles held in the tree itself: each its box (min x, y, z, max x, y, z: square in x and z), u32 0x10000 (0x1010000 for a
	// tile with holes, whose hole samples are 0), a byte, then
	// 137 x 137 little-endian u16 heights in rows along z, each row along x. The box spans 128 cells from the fifth sample; the
	// four samples before it and five after are its neighbours', so tiles side by side share nine.
	const int InlineWidth = 137, InlineLead = 4, InlineCells = 128;
	const uint InlineHoles = 0x1010000;

	sealed record InlineTile( float X, float Z, float Size, float[] Heights, bool Holes );

	static List<InlineTile> InlineTiles( byte[] tree, float heightScale )
	{
		var tiles = new List<InlineTile>();
		int bytes = InlineWidth * InlineWidth * 2;
		for ( int o = 0x88; o + 30 + bytes <= tree.Length; o++ )
		{
			uint kind = BitConverter.ToUInt32( tree, o + 24 );
			if ( kind is not (0x10000 or InlineHoles) ) continue;
			float x0 = BitConverter.ToSingle( tree, o ), y0 = BitConverter.ToSingle( tree, o + 4 ), z0 = BitConverter.ToSingle( tree, o + 8 );
			float x1 = BitConverter.ToSingle( tree, o + 12 ), y1 = BitConverter.ToSingle( tree, o + 16 ), z1 = BitConverter.ToSingle( tree, o + 20 );
			float size = MathF.Round( x1 - x0 );
			if ( !(size >= 16 && size <= 65536) || MathF.Abs( (z1 - z0) - size ) > 0.01f || !(y1 >= y0) || !float.IsFinite( x0 ) || !float.IsFinite( z0 )
				|| MathF.Abs( MathF.Log2( size ) - MathF.Round( MathF.Log2( size ) ) ) > 1e-6f ) continue;

			int n = InlineCells + 1, data = o + 29;
			var heights = new float[n * n];
			for ( int j = 0; j < n; j++ )
				for ( int i = 0; i < n; i++ )
				{
					int at = data + ((InlineLead + j) * InlineWidth + InlineLead + i) * 2;
					heights[j * n + i] = (tree[at] | tree[at + 1] << 8) * heightScale;
				}
			tiles.Add( new InlineTile( x0, z0, size, heights, kind == InlineHoles ) );
			o += 28 + bytes;
		}
		return tiles;
	}

	// The finest tiles everywhere: each tile's quadrants that no smaller tile covers, as 65 x 65 patches.
	static List<TerrainPatch> InlinePatches( List<InlineTile> tiles )
	{
		var at = new HashSet<(float, float, float)>( tiles.Select( t => (t.X, t.Z, t.Size) ) );
		float top = tiles.Max( t => t.Size );
		var patches = new List<TerrainPatch>();
		const int half = InlineCells / 2, n = half + 1;
		foreach ( var t in tiles.DistinctBy( t => (t.X, t.Z, t.Size) ) )
		{
			int depth = (int)MathF.Round( MathF.Log2( top / t.Size ) );
			for ( int q = 0; q < 4; q++ )
			{
				int cx = (q & 1) * half, cz = (q >> 1) * half;
				float x = t.X + (cx == 0 ? 0 : t.Size / 2), z = t.Z + (cz == 0 ? 0 : t.Size / 2);
				if ( at.Contains( (x, z, t.Size / 2) ) ) continue;
				var heights = new float[n * n];
				for ( int j = 0; j < n; j++ )
					for ( int i = 0; i < n; i++ )
						heights[j * n + i] = t.Heights[(cz + j) * (InlineCells + 1) + cx + i];
				patches.Add( new TerrainPatch( x, z, t.Size / 2, n, heights, depth, t.Holes && heights.Contains( 0 ) ) );
			}
		}
		return patches;
	}

	// Payload chunks are listed as u32 size, chunk guid. The header holds the bounds (min at 0x6C, max at 0x78) and, at 0x11, the root's split.
	static (double TopSize, double CentreX, double CentreZ)? Bounds( byte[] tree )
	{
		if ( tree.Length < 0x84 ) return null;
		float minX = BitConverter.ToSingle( tree, 0x6C ), minZ = BitConverter.ToSingle( tree, 0x74 );
		float maxX = BitConverter.ToSingle( tree, 0x78 ), maxZ = BitConverter.ToSingle( tree, 0x80 );
		int split = tree[0x11];
		if ( !float.IsFinite( minX ) || !float.IsFinite( maxX ) || !float.IsFinite( minZ ) || !float.IsFinite( maxZ ) ) return null;
		float width = maxX - minX;
		if ( split is < 1 or > 8 || width < 256 || width > 65536 || MathF.Abs( (maxZ - minZ) - width ) > 1 ) return null;
		return (width / (2.0 * split), (minX + maxX) / 2.0, (minZ + maxZ) / 2.0);
	}

	static List<byte[]> ReadChunks( AssetDatabase db, byte[] tree )
	{
		var chunks = new List<byte[]>();
		int smallest = Widths.Min( w => w * w * 2 );
		for ( int o = 0; o + 20 <= tree.Length; o++ )
		{
			uint size = BitConverter.ToUInt32( tree, o );
			if ( size < smallest || size > 4_000_000 ) continue;
			var guid = new Guid( new ReadOnlySpan<byte>( tree, o + 4, 16 ) );
			if ( !db.Chunks.ContainsKey( guid ) ) continue;
			o += 19;
			chunks.Add( db.GetChunkData( guid ) );
		}
		return chunks;
	}

	static List<Tile> ReadTiles( List<byte[]> chunks, int width )
	{
		int tileBytes = width * width * 2;
		var tiles = new List<Tile>();
		Tile previous = null;
		foreach ( var data in chunks )
		{
			if ( data is null || data.Length < tileBytes ) { previous = null; continue; }

			// A pack starts with four tiles that meet like quadrants (0,1) (1,1) (1,0) (0,0); anything else is one tile and its masks.
			var children = Pack( data, width );
			if ( children is null )
			{
				previous = NewTile( data, 0, width );
				tiles.Add( previous );
				continue;
			}

			tiles.AddRange( children );
			if ( previous is not null )
				foreach ( var (child, q) in children.Zip( new[] { 3, 2, 1, 0 } ) ) { child.PackParent = previous; child.PackQuadrant = q; }
			previous = null;
		}
		return tiles;
	}

	static Tile[] Pack( byte[] data, int width )
	{
		int tileBytes = width * width * 2;
		if ( data.Length < 4 * tileBytes ) return null;
		if ( width == 133 )
			return Quadrants( data, width, PaddedTile133 );

		// The first tile's last 5 columns are the second's first 5: find where the second starts.
		for ( int stride = tileBytes; stride + 3 * tileBytes <= data.Length && 3 * stride + tileBytes <= data.Length; stride += 2 )
		{
			bool seam = true;
			for ( int i = 0; i < width && seam; i++ )
				for ( int k = 0; k < 5 && seam; k++ )
					seam = Sample( data, 0, width, width - 5 + k, i ) == Sample( data, stride, width, k, i );
			if ( !seam ) continue;
			var pack = Quadrants( data, width, stride );
			if ( pack is not null ) return pack;
		}
		return null;
	}

	static int Sample( byte[] data, int offset, int width, int x, int y ) => BitConverter.ToUInt16( data, offset + (y * width + x) * 2 );

	static Tile[] Quadrants( byte[] data, int width, int stride )
	{
		if ( 3L * stride + width * width * 2 > data.Length ) return null;
		var c = Enumerable.Range( 0, 4 ).Select( k => NewTile( data, k * stride, width ) ).ToArray();
		bool quadrants = Seam( c[3], c[2], true ) && Seam( c[0], c[1], true ) && Seam( c[3], c[0], false ) && Seam( c[2], c[1], false );
		return quadrants ? c : null;
	}

	static Tile NewTile( byte[] data, int offset, int width )
	{
		var h = new ushort[width * width];
		Buffer.BlockCopy( data, offset, h, 0, width * width * 2 );
		bool flat = true;
		for ( int i = 1; i < h.Length && flat; i++ ) flat = h[i] == h[0];
		return new Tile { H = h, W = width, Flat = flat };
	}
}
