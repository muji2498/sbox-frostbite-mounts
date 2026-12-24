using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Frostbite.Levels;

namespace FrostbiteMounts;

/// <summary>
/// A level's terrain as a model resource.
/// </summary>
sealed class FrostbiteTerrainLoader( string levelName ) : ResourceLoader<FrostbiteGameMount>
{
	public static string NameOf( string levelName ) => levelName + "_terrain";
	internal static readonly ConcurrentDictionary<(string Mount, string Level), string> Known = new();

	// Terrain and what's drawn over it, read and shaped on another thread while the level's meshes load, taken by their loads.
	static readonly ConcurrentDictionary<(string Mount, string Level), Task<List<FrostbiteTerrain.Cell>>> Reading = new();
	static readonly ConcurrentDictionary<(string Mount, string Level), Task<List<FrostbiteTerrainDecalLoader.Part>>> ReadingDecals = new();

	/// <summary>Starts reading a level's terrain on a worker thread, for its models' loads to take.</summary>
	internal static void ReadAhead( FrostbiteGameMount host, string levelName, Frostbite.AssetDatabase db, string terrain )
	{
		var mount = host.Ident;
		// Handed over by the worker itself: the engine's own task comes back through the main thread, which waits on it.
		var read = new TaskCompletionSource<List<FrostbiteTerrain.Cell>>();
		var decals = new TaskCompletionSource<List<FrostbiteTerrainDecalLoader.Part>>();
		var cover = new TaskCompletionSource<FrostbiteGroundCover.Cover>();
		Reading[(mount, levelName)] = read.Task;
		if ( db.Formats.TerrainDecals is not null ) ReadingDecals[(mount, levelName)] = decals.Task;
		var quality = FrostbiteGroundCover.Quality;
		if ( db.Formats.TerrainScatter is not null ) FrostbiteGroundCover.Register( mount, levelName, quality, cover.Task );
		_ = GameTask.RunInThreadAsync( () =>
		{
			try
			{
				var patches = TerrainReader.Read( db, terrain );
				read.SetResult( FrostbiteTerrain.Geometry( patches, FrostbiteTerrain.Materials( db, terrain ) ) );
				decals.SetResult( FrostbiteTerrainDecalLoader.Geometry( db, terrain, patches ) );
				cover.SetResult( FrostbiteGroundCover.Read( host, db, levelName, terrain, quality, patches ) );
			}
			catch ( Exception e )
			{
				read.TrySetException( e );
				decals.TrySetException( e );
				cover.TrySetException( e );
			}
		} );
	}

	/// <summary>What's drawn over a level's terrain, if it's being read ahead.</summary>
	internal static List<FrostbiteTerrainDecalLoader.Part> TakeDecals( string mount, string levelName ) =>
		ReadingDecals.TryRemove( (mount, levelName), out var reading ) ? reading.Result : null;

	/// <summary>A level's terrain, null where it has none.</summary>
	internal static string TerrainOf( FrostbiteGameMount host, string levelName )
	{
		if ( !Known.TryGetValue( (host.Ident, levelName), out var terrain ) )
			Known[(host.Ident, levelName)] = terrain = LevelReader.Read( host.Database, levelName ).Terrain;
		return terrain;
	}

	protected override object Load() => LiveResources.Get( Path, Read );

	Model Read()
	{
		var db = Host.Database;
		if ( db is null ) return Model.Error;

		try
		{
			if ( TerrainOf( Host, levelName ) is not { } terrain ) return Model.Error;

			var cells = Reading.TryRemove( (Host.Ident, levelName), out var reading ) ? reading.Result
				: FrostbiteTerrain.Geometry( TerrainReader.Read( db, terrain ), FrostbiteTerrain.Materials( db, terrain ) );
			return FrostbiteTerrain.Build( NameOf( levelName ), cells, Material( terrain ), db.Conventions ) ?? Model.Error;
		}
		catch ( Exception e )
		{
			Log.Warning( $"{Host.Title} {levelName}: terrain failed: {e.Message}" );
			return Model.Error;
		}
	}

	Material Material( string terrain )
	{
		// Named for the level: materials are shared by name.
		var material = FrostbiteMaterials.New( $"{NameOf( levelName )}_ground", FrostbiteMaterials.ShaderPath );
		FrostbiteMaterials.SetFlatNormal( material );

		TerrainSurface surface = default;
		try { surface = TerrainReader.SurfaceTextures( Host.Database, terrain, levelName ); }
		catch ( Exception e ) { Log.Warning( $"{Host.Title} {levelName}: terrain textures failed: {e.Message}" ); }

		// Without a colour map, ground the shader colours itself is its plain colour, else a neutral earth.
		var plain = surface.Plain is { } p ? new byte[] { (byte)(p.x * 255), (byte)(p.y * 255), (byte)(p.z * 255), 255 } : new byte[] { 118, 108, 86, 255 };
		material.Set( "g_tColor", surface.Color is not null && Host.LoadTexture( surface.Color ) is { } colorTex
			? colorTex : Texture.Create( 1, 1 ).WithData( plain ).Finish() );
		if ( surface.Color is not null ) FrostbiteMaterials.SetPackedSnow( material, Host, surface.Color );
		// The means are of sRGB texels, the shader's are linear.
		static float Linear( float c ) => MathF.Pow( c, 2.2f );
		float mean = Linear( surface.DetailMean );
		material.Set( "g_vDetailTint", surface.Tint is { } tint && surface.Color?.Contains( "snow" ) == false
			? new Vector4( Linear( tint.x ) / mean, Linear( tint.y ) / mean, Linear( tint.z ) / mean, 1 ) : new Vector4( 1, 1, 1, 0 ) );
		material.Set( "g_flSmoothnessInAlpha", 0f );
		material.Set( "g_flAlphaTest", 0f );
		if ( Normal( surface.Normal ) is { } normal )
		{
			material.Set( "g_tNormal", normal.Texture );
			material.Set( "g_flNormalInAlphaGreen", normal.AlphaGreen ? 1f : 0f );
		}

		material.Set( "g_flSteep", 0f );
		if ( surface.SteepColor is not null && Host.LoadTexture( surface.SteepColor ) is { } steepTex )
		{
			material.Set( "g_tSteepColor", steepTex );
			material.Set( "g_flSteep", 1f );
			var steepNormal = Normal( surface.SteepNormal );
			material.Set( "g_tSteepNormal", steepNormal?.Texture ?? Texture.Create( 1, 1 ).WithData( new byte[] { 128, 128, 255, 255 } ).Finish() );
			material.Set( "g_flSteepNormalInAlphaGreen", steepNormal?.AlphaGreen == true ? 1f : 0f );
		}
		ListProgram( material, terrain );
		return material;
	}

	// Has the ground drawn with its layers blended once their program is compiled. Until then, and where they aren't read, those two textures
	// stand for them.
	void ListProgram( Material material, string terrain )
	{
		var (host, level) = (Host, levelName);
		TerrainLayerMap map = null;
		FrostbiteShaderPrograms.Add( host.Ident, material, FrostbiteMaterials.ShaderPath, () => (null, () =>
		{
			if ( TerrainReader.Ground( host.Database, terrain, level ) is not { } ground ) return null;
			map = ground.Map;
			Log.Trace( $"{host.Title} {level}: {map.Layers.Length} terrain layers, {ground.Program.Textures.Length} textures" );
			return ground.Program;
		}), ( to, textures ) => SetGround( to, map, textures ) );
	}

	// What frostbite_terrain.hlsl reads.
	static void SetGround( Material material, TerrainLayerMap map, Texture[] textures )
	{
		const int IndexWidth = 1024;
		var index = new byte[(map.Index.Length + IndexWidth - 1) / IndexWidth * IndexWidth * sizeof( uint )];
		Buffer.BlockCopy( map.Index, 0, index, 0, map.Index.Length * sizeof( uint ) );
		material.Set( "g_tTerrainIndex", Texture.Create( IndexWidth, index.Length / IndexWidth / sizeof( uint ), ImageFormat.RGBA8888 ).WithStaticUsage().WithData( index ).Finish() );
		if ( map.Masks is { } masks )
		{
			material.Set( "g_tTerrainMasks", Texture.Create( masks.Width, masks.Height, ImageFormat.I8 ).WithStaticUsage().WithData( masks.Data ).Finish() );
			material.Set( "g_vTerrainMaskPages", new Vector4( masks.Across, masks.Page, masks.Border, 0 ) );
		}
		if ( map.Colors is { } colors )
		{
			material.Set( "g_tTerrainColors", Texture.Create( colors.Width, colors.Height, ImageFormat.DXT1 ).WithStaticUsage().WithData( colors.Data ).Finish() );
			material.Set( "g_vTerrainColorPages", new Vector4( colors.Across, colors.Page, colors.Border, 0 ) );
		}
		material.Set( "g_vTerrainArea", new Vector4( map.Area.X, map.Area.Z, map.Area.Size, map.CoarseSide ) );
		material.Set( "g_vTerrainColorArea", new Vector4( map.ColorArea.X, map.ColorArea.Z, map.ColorArea.Size, map.ColorSide ) );
		material.Set( "g_vTerrainIndex", new Vector4( map.FineSide, map.Layers.Length, map.RowsAt, map.ColorsAt ) );

		// Read by their places in the bindless table; the material keeps the textures themselves too, so they stay loaded.
		for ( int i = 0; i < textures.Length; i++ ) material.Set( $"g_tTerrain{i}", textures[i] );
		float Place( int slot ) => slot < textures.Length ? textures[slot].Index : 0;
		for ( int i = 0; i < TerrainProgram.MaxTextures; i += 4 )
			material.Set( $"g_vTerrainTextures{i / 4}", new Vector4( Place( i ), Place( i + 1 ), Place( i + 2 ), Place( i + 3 ) ) );
		material.Set( "g_flSteep", 0f );
	}

	(Texture Texture, bool AlphaGreen)? Normal( string name )
	{
		if ( name is null || Host.LoadTexture( name ) is not { } texture ) return null;
		return (texture, Host.Database.Res.TryGetValue( name, out var res ) && Host.Database.ReadTexture( res ).NormalInAlphaGreen);
	}
}
