using System;
using System.Collections.Concurrent;
using Frostbite.Levels;

namespace FrostbiteMounts;

/// <summary>
/// A level's terrain as a model resource.
/// </summary>
sealed class FrostbiteTerrainLoader( string levelName ) : ResourceLoader<FrostbiteGameMount>
{
	public static string NameOf( string levelName ) => levelName + "_terrain";
	internal static readonly ConcurrentDictionary<(string Mount, string Level), (string Terrain, float WorldSize)> Known = new();

	// Terrain read and shaped on another thread while the level's meshes load, taken by the terrain's load.
	static readonly ConcurrentDictionary<(string Mount, string Level), System.Threading.Tasks.Task<System.Collections.Generic.List<FrostbiteTerrain.Cell>>> Reading = new();

	/// <summary>Starts reading a level's terrain on a worker thread, for its model's load to take.</summary>
	internal static void ReadAhead( string mount, string levelName, Frostbite.AssetDatabase db, string terrain, float worldSize )
	{
		// Handed over by the worker itself: the engine's own task comes back through the main thread, which waits on it.
		var read = new System.Threading.Tasks.TaskCompletionSource<System.Collections.Generic.List<FrostbiteTerrain.Cell>>();
		Reading[(mount, levelName)] = read.Task;
		_ = GameTask.RunInThreadAsync( () =>
		{
			try { read.SetResult( FrostbiteTerrain.Geometry( TerrainReader.Read( db, terrain, worldSize ) ) ); }
			catch ( Exception e ) { read.SetException( e ); }
		} );
	}

	protected override object Load() => LiveResources.Get( Path, Read );

	Model Read()
	{
		var db = Host.Database;
		if ( db is null ) return Model.Error;

		try
		{
			if ( !Known.TryGetValue( (Host.Ident, levelName), out var known ) )
			{
				var level = LevelReader.Read( db, levelName );
				Known[(Host.Ident, levelName)] = known = (level.Terrain, level.WorldSize);
			}
			if ( known.Terrain is null ) return Model.Error;

			var cells = Reading.TryRemove( (Host.Ident, levelName), out var reading ) ? reading.Result
				: FrostbiteTerrain.Geometry( TerrainReader.Read( db, known.Terrain, known.WorldSize ) );
			return FrostbiteTerrain.Build( NameOf( levelName ), cells, Material( known.Terrain ) ) ?? Model.Error;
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
		return material;
	}

	(Texture Texture, bool AlphaGreen)? Normal( string name )
	{
		if ( name is null || Host.LoadTexture( name ) is not { } texture ) return null;
		return (texture, Host.Database.Res.TryGetValue( name, out var res ) && Host.Database.ReadTexture( res ).NormalInAlphaGreen);
	}
}
