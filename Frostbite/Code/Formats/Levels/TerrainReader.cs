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
	// The finest heights available everywhere: each tile's quadrants that no finer tile covers.
	public static List<TerrainPatch> Read( AssetDatabase db, string terrainName ) => Read( db, terrainName, out _ );

	public static List<TerrainPatch> Read( AssetDatabase db, string terrainName, out string report )
	{
		var tree = Tree( db, terrainName, false );
		var patches = new List<TerrainPatch>();
		int tiles = 0;
		void Add( TerrainTree.Tile tile )
		{
			if ( tile.HasHeights ) tiles++;
			for ( int q = 0; q < TerrainTree.Quadrants.Length; q++ )
			{
				var child = tile.Children.Length > 0 ? tile.Children[q] : null;
				if ( tile.HasHeights && child is not { HasHeights: true } and not { Disabled: true } ) patches.Add( Quadrant( tree, tile, q ) );
				if ( child is not null && !child.Disabled ) Add( child );
			}
		}
		Add( tree.Root );
		report = $"{tiles} tiles of {tree.Width} in {tree.Root.Size} m";
		return patches;
	}

	internal static TerrainTree Tree( AssetDatabase db, string terrainName, bool withLayers ) => new( db, TreeData( db, terrainName ), withLayers );

	internal static byte[] TreeData( AssetDatabase db, string terrainName )
	{
		var terrain = db.GetPartition( terrainName )?.Root;
		if ( terrain?.Type != "TerrainData" ) throw new InvalidOperationException( $"{terrainName} isn't terrain" );
		if ( terrain["TerrainStreamingTreeResource"] is not ulong rid || !db.ResByRid.TryGetValue( rid, out var res ) )
			throw new InvalidOperationException( $"{terrainName}: no streaming tree" );
		return db.GetResData( res );
	}

	/// <summary>
	/// The terrain's layers as the game blends them: the program that draws them, and the map of where each is. Null where the game's shaders
	/// or masks for them aren't read.
	/// </summary>
	public static (TerrainProgram Program, TerrainLayerMap Map)? Ground( AssetDatabase db, string terrainName, string levelName )
	{
		if ( TerrainLayers.Read( db, terrainName, levelName ) is not { } layers ) return null;
		if ( TerrainLayerMap.Read( Tree( db, terrainName, true ), layers.Layers.Select( l => (byte)l.Index ) ) is not { } map ) return null;
		var program = TerrainProgram.Create( layers, map.Layers, t => db.Res.TryGetValue( t, out var res ) && db.ReadTexture( res ).IsSrgb );
		return program is null ? null : (program, map);
	}

	static TerrainPatch Quadrant( TerrainTree tree, TerrainTree.Tile tile, int q )
	{
		var heights = tree.Heights( tile, q );
		float half = tile.Size / 2;
		return new TerrainPatch( tile.X + TerrainTree.Quadrants[q].X * half, tile.Z + TerrainTree.Quadrants[q].Z * half, half, tree.Cells / 2 + 1, heights,
			tile.Depth, tile.Holes && heights.Contains( 0 ) );
	}

	// The two of the terrain's ground textures that cover the most, for ground its layers aren't read for, and until they're drawn.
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
}
