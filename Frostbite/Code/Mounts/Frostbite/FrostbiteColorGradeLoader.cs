using System;
using Frostbite.Levels;
using Frostbite.Resources;

namespace FrostbiteMounts;

/// <summary>
/// A level's colour grading cube as a lookup texture.
/// </summary>
sealed class FrostbiteColorGradeLoader( string levelName ) : ResourceLoader<FrostbiteGameMount>
{
	public static string NameOf( string levelName ) => levelName + "_colorgrade";

	protected override object Load()
	{
		var db = Host.Database;
		if ( db is null ) return null;
		try
		{
			if ( !FrostbiteSkyLoader.Known.TryGetValue( (Host.Ident, levelName, null), out var environment ) )
				FrostbiteSkyLoader.Known[(Host.Ident, levelName, null)] = environment = LevelReader.Read( db, levelName ).Environment;
			return Build( Host, environment, Path );
		}
		catch ( Exception e )
		{
			Log.Warning( $"{Host.Title} {levelName}: colour grade failed: {e.Message}" );
			return null;
		}
	}

	internal static Texture Build( FrostbiteGameMount host, LevelEnvironment environment, string name )
	{
		var db = host.Database;
		if ( db is null || environment?.ColorGradingTexture is not { } cube || !db.Res.TryGetValue( cube, out var res ) ) return null;

		var header = db.ReadTexture( res );
		var data = db.GetChunkData( header.ChunkId );
		int n = header.Width;
		if ( header.Type != TextureType.TT_3d || n < 2 || header.Height != n || data is null || data.Length < n * n * n * 4 ) return null;

		var strip = new byte[256 * 16 * 4];
		for ( int b = 0; b < 16; b++ )
			for ( int g = 0; g < 16; g++ )
				for ( int r = 0; r < 16; r++ )
				{
					int o = (g * 256 + b * 16 + r) * 4;
					// s&box grades linear colour; the cube maps gamma encoded colour to gamma encoded colour.
					for ( int c = 0; c < 3; c++ )
						strip[o + c] = (byte)MathF.Round( 255 * ToLinear( Sample( data, n, ToGamma( r / 15f ), ToGamma( g / 15f ), ToGamma( b / 15f ), c ) / 255 ) );
					strip[o + 3] = 255;
				}
		return Texture.Create( 256, 16 ).WithName( name ).WithStaticUsage().WithData( strip ).Finish();
	}

	static float ToGamma( float v ) => v <= 0.0031308f ? v * 12.92f : 1.055f * MathF.Pow( v, 1 / 2.4f ) - 0.055f;
	static float ToLinear( float v ) => v <= 0.04045f ? v / 12.92f : MathF.Pow( (v + 0.055f) / 1.055f, 2.4f );

	static float Sample( byte[] cube, int n, float r, float g, float b, int channel )
	{
		float x = r * (n - 1), y = g * (n - 1), z = b * (n - 1);
		int x0 = (int)x, y0 = (int)y, z0 = (int)z;
		int x1 = Math.Min( x0 + 1, n - 1 ), y1 = Math.Min( y0 + 1, n - 1 ), z1 = Math.Min( z0 + 1, n - 1 );
		float fx = x - x0, fy = y - y0, fz = z - z0;
		float At( int xi, int yi, int zi ) => cube[((zi * n + yi) * n + xi) * 4 + channel];
		float Lerp( float a, float c, float t ) => a + (c - a) * t;
		return Lerp(
			Lerp( Lerp( At( x0, y0, z0 ), At( x1, y0, z0 ), fx ), Lerp( At( x0, y1, z0 ), At( x1, y1, z0 ), fx ), fy ),
			Lerp( Lerp( At( x0, y0, z1 ), At( x1, y0, z1 ), fx ), Lerp( At( x0, y1, z1 ), At( x1, y1, z1 ), fx ), fy ), fz );
	}
}
