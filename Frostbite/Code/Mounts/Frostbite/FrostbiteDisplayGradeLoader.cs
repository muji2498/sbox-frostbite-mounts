using System;
using Frostbite.Levels;

namespace FrostbiteMounts;

/// <summary>
/// A level's HDR grade as the material its tonemapping draws the curve with.
/// </summary>
sealed class FrostbiteDisplayGradeLoader( string levelName ) : ResourceLoader<FrostbiteGameMount>
{
	public static string NameOf( string levelName ) => levelName + "_displaygrade";

	internal const string Lookup = "g_tLookup";

	const string Shader = "shaders/frostbite/frostbite_grade.shader";

	protected override object Load()
	{
		var db = Host.Database;
		if ( db is null ) return null;
		try
		{
			if ( !FrostbiteSkyLoader.Known.TryGetValue( (Host.Ident, levelName, null), out var environment ) )
				FrostbiteSkyLoader.Known[(Host.Ident, levelName, null)] = environment = LevelReader.Read( db, levelName ).Environment;
			if ( environment is null ) return null;
			return Build( DisplayGrade.Bake( db, environment ), Path );
		}
		catch ( Exception e )
		{
			Log.Warning( $"{Host.Title} {levelName}: display grade failed: {e.Message}" );
			return null;
		}
	}

	internal static Material Build( float[] lookup, string name )
	{
		var material = FrostbiteMaterials.New( name, Shader );
		material.Set( Lookup, Texture.Create( DisplayGrade.Size * DisplayGrade.Size, DisplayGrade.Size, ImageFormat.RGBA32323232F )
			.WithName( name + "_lookup" ).WithDynamicUsage().WithData( Strip( lookup ) ).Finish() );
		return material;
	}

	// The lookup laid out flat, its blue slices side by side.
	internal static byte[] Strip( float[] lookup )
	{
		const int n = DisplayGrade.Size;
		var texels = new float[n * n * n * 4];
		for ( int b = 0; b < n; b++ )
			for ( int g = 0; g < n; g++ )
				for ( int r = 0; r < n; r++ )
				{
					int from = ((b * n + g) * n + r) * 3, to = ((g * n + b) * n + r) * 4;
					for ( int c = 0; c < 3; c++ ) texels[to + c] = lookup[from + c];
					texels[to + 3] = 1;
				}
		var bytes = new byte[texels.Length * 4];
		Buffer.BlockCopy( texels, 0, bytes, 0, bytes.Length );
		return bytes;
	}
}
