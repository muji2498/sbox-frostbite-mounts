using System;
using Frostbite.Resources;

namespace Frostbite.Levels;

/// <summary>
/// How a photometric level's exposed light becomes what the screen shows: graded by the environment's HDR cube, then mapped to a
/// standard display by a shoulder that bleaches bright colours and keeps their hue. The steps are the engine's own (its
/// ColorCubeInterpolateCS shader), baked into one lookup as it bakes them. The lookup takes light as ST 2084 codes, 1 being 100
/// nits, and gives sRGB codes.
/// An engine without HDR cubes has a film curve instead, and grades what that gives: its Tonemap shader, baked into the same lookup.
/// </summary>
public static class DisplayGrade
{
	// The side of the cubes the engine grades HDR light with.
	public const int Size = 33;

	// What linear 1 is of the 10000 nits ST 2084 runs to.
	const float PaperWhite = 0.01f;

	/// <summary>
	/// The lookup's sRGB codes: three floats a texel, red across, then green, then blue. An environment without an HDR cube is only
	/// mapped to the display.
	/// </summary>
	public static float[] Bake( AssetDatabase db, LevelEnvironment environment )
	{
		if ( environment.FilmsLight ) return BakeFilm( db, environment );
		var cube = ReadCube( db, environment.HdrColorGradingTexture );
		var lookup = new float[Size * Size * Size * 3];
		int at = 0;
		for ( int b = 0; b < Size; b++ )
			for ( int g = 0; g < Size; g++ )
				for ( int r = 0; r < Size; r++ )
				{
					var code = cube is null ? new Vector3( r, g, b ) / (Size - 1) : cube[(b * Size + g) * Size + r];
					if ( environment.HasColorCorrection ) code = Correct( code, environment );
					var light = new Vector3( FromPq( code.x ), FromPq( code.y ), FromPq( code.z ) ) / PaperWhite;
					var shown = ToDisplay( light );
					lookup[at++] = ToSrgb( shown.x );
					lookup[at++] = ToSrgb( shown.y );
					lookup[at++] = ToSrgb( shown.z );
				}
		return lookup;
	}

	static float[] BakeFilm( AssetDatabase db, LevelEnvironment environment )
	{
		var cube = environment.HasColorCorrection ? DisplayCube.Read( db, environment.ColorGradingTexture ) : null;
		var light = new float[Size];
		for ( int i = 0; i < Size; i++ ) light[i] = Film( FromPq( i / (Size - 1f) ) / PaperWhite, environment.TonemapMethod );
		var lookup = new float[Size * Size * Size * 3];
		int at = 0;
		for ( int b = 0; b < Size; b++ )
			for ( int g = 0; g < Size; g++ )
				for ( int r = 0; r < Size; r++ )
				{
					var code = new Vector3( light[r], light[g], light[b] );
					if ( cube is not null ) code = cube.At( code );
					if ( environment.HasColorCorrection ) code = Correct( code, environment );
					lookup[at++] = Math.Clamp( code.x, 0, 1 );
					lookup[at++] = Math.Clamp( code.y, 0, 1 );
					lookup[at++] = Math.Clamp( code.z, 0, 1 );
				}
		return lookup;
	}

	// The sRGB code light is filmed as, by TonemapMethod: exponential, filmic, or as it is.
	static float Film( float light, int method )
	{
		switch ( method )
		{
			case 1:
				float v = MathF.Max( light - 0.004f, 0 );
				return v * (6.2f * v + 0.5f) / (v * (6.2f * v + 1.7f) + 0.06f);
			case 2:
				float over = 0.985521f * light, under = 0.774597f * light;
				return ToSrgb( over * (over + 0.058662f) / ((under + 0.048281f) * (under + 1.24271f)) );
			default: return ToSrgb( light );
		}
	}

	// An HDR grade's cube: ten bits a channel, its green running up the rows. Null where there's none.
	static Vector3[] ReadCube( AssetDatabase db, string name )
	{
		if ( name is null || !db.Res.TryGetValue( name, out var res ) ) return null;
		var header = db.ReadTexture( res );
		var data = db.GetChunkData( header.ChunkId );
		if ( header.Type != TextureType.TT_3d || header.Width != Size || header.Height != Size || data is null || data.Length < Size * Size * Size * 4 ) return null;

		var cube = new Vector3[Size * Size * Size];
		for ( int b = 0; b < Size; b++ )
			for ( int g = 0; g < Size; g++ )
				for ( int r = 0; r < Size; r++ )
				{
					uint packed = BitConverter.ToUInt32( data, ((b * Size + Size - 1 - g) * Size + r) * 4 );
					cube[(b * Size + g) * Size + r] = new Vector3( packed & 1023, packed >> 10 & 1023, packed >> 20 & 1023 ) / 1023f;
				}
		return cube;
	}

	// The colour correction's sliders, on the graded codes: saturation about their grey, contrast about the middle.
	static Vector3 Correct( Vector3 code, LevelEnvironment environment )
	{
		float grey = code.x * 0.2126f + code.y * 0.7152f + code.z * 0.0722f;
		float One( float c, float brightness, float contrast, float saturation ) =>
			((grey + (c - grey) * saturation - 0.5f) * contrast + 0.5f) * brightness;
		var (b, c, s) = (environment.Brightness, environment.Contrast, environment.Saturation);
		return new Vector3( One( code.x, b.x, c.x, s.x ), One( code.y, b.y, c.y, s.y ), One( code.z, b.z, c.z, s.z ) );
	}

	/// <summary>Light (1 is 100 nits) as a standard display shows it, 0 to 1 linear.</summary>
	public static Vector3 ToDisplay( Vector3 rgb )
	{
		// Desaturated in ICtCp as it brightens, all of it gone at ST 2084's top.
		var lms = new Vector3(
			0.295764f * rgb.x + 0.623072f * rgb.y + 0.081143f * rgb.z,
			0.156191f * rgb.x + 0.727251f * rgb.y + 0.116490f * rgb.z,
			0.035122f * rgb.x + 0.156593f * rgb.y + 0.808151f * rgb.z );
		float l = ToPq( lms.x * PaperWhite ), m = ToPq( lms.y * PaperWhite ), s = ToPq( lms.z * PaperWhite );
		float intensity = 0.5f * (l + m);
		float keep = Math.Clamp( (1 - intensity) / 0.6f, 0, 1 );
		keep = MathF.Pow( keep * keep * (3 - 2 * keep), 1.33f );
		float ct = (1.6137f * l - 3.3234f * m + 1.7097f * s) * keep;
		float cp = (4.378f * l - 4.2455f * m - 0.1325f * s) * keep;
		l = FromPq( intensity + 0.008605f * ct + 0.111036f * cp ) / PaperWhite;
		m = FromPq( intensity - 0.008605f * ct - 0.111036f * cp ) / PaperWhite;
		s = FromPq( intensity + 0.560049f * ct - 0.320637f * cp ) / PaperWhite;
		var xyz = new Vector3(
			2.070180f * l - 1.326457f * m + 0.206616f * s,
			0.364988f * l + 0.680467f * m - 0.045422f * s,
			-0.049596f * l - 0.049421f * m + 1.187996f * s );
		var bleached = new Vector3(
			3.240455f * xyz.x - 1.537139f * xyz.y - 0.498532f * xyz.z,
			-0.969266f * xyz.x + 1.876011f * xyz.y + 0.041556f * xyz.z,
			0.055643f * xyz.x - 0.204026f * xyz.y + 1.057225f * xyz.z );

		// Its brightest channel rolled off with the others in proportion, which keeps the hue, mixed with each rolled off alone.
		float brightest = MathF.Max( bleached.x, MathF.Max( bleached.y, bleached.z ) );
		var hued = brightest > 0 ? bleached * (Shoulder( brightest ) / brightest) : Vector3.Zero;
		var each = new Vector3( Shoulder( rgb.x ), Shoulder( rgb.y ), Shoulder( rgb.z ) );
		return hued + (each - hued) * MathF.Min( intensity, 1 );
	}

	// As it is up to a quarter of the display's white, then easing towards that white.
	static float Shoulder( float v ) => v < 0.25f ? v : 0.25f + 0.75f * (1 - MathF.Exp( (0.25f - v) / 0.75f ));

	// ST 2084, of 10000 nits.
	public static float ToPq( float v )
	{
		float p = MathF.Pow( MathF.Max( v, 0 ), 0.1593017578f );
		return MathF.Pow( (0.8359375f + 18.8515625f * p) / (1 + 18.6875f * p), 78.84375f );
	}

	public static float FromPq( float code )
	{
		float p = MathF.Pow( Math.Clamp( code, 0, 1 ), 1 / 78.84375f );
		return MathF.Pow( MathF.Max( p - 0.8359375f, 0 ) / (18.8515625f - 18.6875f * p), 1 / 0.1593017578f );
	}

	static float ToSrgb( float v )
	{
		v = Math.Clamp( v, 0, 1 );
		return v <= 0.0031308f ? v * 12.92f : 1.055f * MathF.Pow( v, 1 / 2.4f ) - 0.055f;
	}
}
