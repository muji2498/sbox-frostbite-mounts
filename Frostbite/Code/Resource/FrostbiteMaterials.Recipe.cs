using System;
using System.Collections.Concurrent;
using System.Linq;
using Frostbite;
using Frostbite.Dxbc;
using Frostbite.Resources;
using Frostbite.Video;

namespace FrostbiteMounts;

sealed partial class FrostbiteMaterials
{
	static readonly ConcurrentDictionary<(string Mount, string Name), SurfaceTexture> TextureInfos = new();

	// Sets a material's colour recipe; false, and nothing set, when there's no recipe to read.
	bool SetRecipe( Material material, MeshSetSection section )
	{
		long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
		try
		{
			var recipe = _sources.Recipe( section, TextureInfo, msg => Log.Trace( $"{_host.Title}: {msg}" ) );
			if ( recipe is null ) return false;

			var textures = recipe.Taps.Select( t => _host.LoadTexture( t.Texture ) ).ToList();
			if ( textures.Any( t => t is null ) ) return false;
			for ( int i = 0; i < recipe.Taps.Count; i++ )
			{
				var tap = recipe.Taps[i];
				material.Set( $"g_tTap{i}", textures[i] );
				material.Set( $"g_vTap{i}U", new Vector4( tap.U.x, tap.U.y, tap.U.z, tap.U.w ) );
				material.Set( $"g_vTap{i}V", new Vector4( tap.V.x, tap.V.y, tap.V.z, tap.V.w ) );
				material.Set( $"g_vTap{i}Channel", new Vector4( tap.Channel[0], tap.Channel[1], tap.Channel[2], tap.Channel[3] ) );
				material.Set( $"g_vTap{i}Mean", new Vector4( tap.Mean[0], tap.Mean[1], tap.Mean[2], tap.Mean[3] ) );
				material.Set( $"g_vTap{i}MeanRgb", new Vector4( tap.MeanRgb.x, tap.MeanRgb.y, tap.MeanRgb.z, tap.Linear ? 1 : 0 ) );
				material.Set( $"g_vTap{i}Weight", new Vector4( tap.Weight.x, tap.Weight.y, tap.Weight.z, tap.Source ) );
			}
			material.Set( "g_vRecipe", new Vector4( recipe.Scale.x, recipe.Scale.y, recipe.Scale.z, recipe.Taps.Count ) );
			return true;
		}
		catch ( Exception e )
		{
			Log.Trace( $"{_host.Title}: no recipe for {_meshName} #{section.MaterialId}: {e.Message}" );
			return false;
		}
		finally { LoadProfile.Add( "  recipe", t0 ); }
	}

	// Sets the glow a material's shader graph adds over its lit colour: HDR colour x one texture's factor. The colour is
	// the mesh material's; an object's variation or the level's logic may give it another (FrostbiteGlow).
	void SetEmission( Material material, MeshSetSection section )
	{
		long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
		try
		{
			if ( _sources.Emission( section, TextureInfo, msg => Log.Trace( $"{_host.Title}: {msg}" ) ) is not { } found ) return;
			var (glow, scale) = found;

			if ( glow.Taps.Count > 0 )
			{
				var tap = glow.Taps[0];
				if ( _host.LoadTexture( tap.Texture ) is not { } texture ) return;
				material.Set( "g_tEmission", texture );
				material.Set( "g_vEmissionU", new Vector4( tap.U.x, tap.U.y, tap.U.z, tap.U.w ) );
				material.Set( "g_vEmissionV", new Vector4( tap.V.x, tap.V.y, tap.V.z, tap.V.w ) );
				material.Set( "g_vEmissionChannel", new Vector4( tap.Channel[0], tap.Channel[1], tap.Channel[2], tap.Channel[3] ) );
				material.Set( "g_vEmissionMean", new Vector4( tap.Mean[0], tap.Mean[1], tap.Mean[2], tap.Mean[3] ) );
				material.Set( "g_vEmissionMeanRgb", new Vector4( tap.MeanRgb.x, tap.MeanRgb.y, tap.MeanRgb.z, tap.Linear ? 1 : 0 ) );
				material.Set( "g_vEmissionWeight", new Vector4( tap.Weight.x, tap.Weight.y, tap.Weight.z, tap.Source ) );
			}
			material.Set( "g_vEmission", new Vector4( scale.x, scale.y, scale.z, 1 + glow.Taps.Count ) );
		}
		catch ( Exception e )
		{
			Log.Trace( $"{_host.Title}: no glow for {_meshName} #{section.MaterialId}: {e.Message}" );
		}
		finally { LoadProfile.Add( "  glow", t0 ); }
	}

	SurfaceTexture TextureInfo( string name ) => TextureInfo( _host, name );

	/// <summary>What a shader's translation asks of a texture it reads; null for one the game doesn't have.</summary>
	public static SurfaceTexture TextureInfo( FrostbiteGameMount host, string name ) => TextureInfos.GetOrAdd( (host.Ident, name), _ =>
	{
		// A dim picture of no colour.
		if ( MoviePlanes.Has( name ) ) return new SurfaceTexture( name == MoviePlanes.Brightness ? new[] { 0.3f, 0, 0, 1 } : new[] { 0.5f, 0, 0, 1 }, new float[4], false );
		var db = host.Database;
		if ( !db.Res.TryGetValue( name, out var res ) ) return null;
		var header = db.ReadTexture( res );
		var (small, texels) = db.ReadTexels( header, TextureDecoder.StatsMip( header ) );
		var stats = TextureDecoder.Stats( small, texels );
		return stats is { } s ? new SurfaceTexture( s.Mean, s.Deviation, header.IsSrgb ) : null;
	} );
}
