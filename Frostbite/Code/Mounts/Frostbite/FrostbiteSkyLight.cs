using System;
using System.Collections.Concurrent;
using System.Linq;
using Frostbite.Levels;
using Frostbite.Resources;

namespace FrostbiteMounts;

/// <summary>
/// The light a photometric level's sky gives, taken from the sky it draws: its Enlighten sky box is only as true as the level's
/// own bake needed it to be, so it counts only where it's the brighter, as round an interior.
/// </summary>
sealed class FrostbiteSkyLight
{
	// Elevations the sky is averaged along.
	const int RowCount = 8;

	// How wide a mip its colours are taken from.
	const int PictureSize = 512;

	// The sky's light by elevation, zenith first, and what the ground sends back.
	public Vector3[] Rows { get; private init; }
	public Vector3 Ground { get; private init; }

	// The light of a uniform sky that lights a surface facing up as this one does.
	public Vector3 Sky { get; private init; }

	// The sky gradient's light at the horizon, which distant things fade to; null where the fog has its own colour.
	public Vector3? Fog { get; private init; }

	/// <summary>What there is to see far off whichever way one looks, the sky or what's under it; null where the sky is known by elevation alone.</summary>
	public Func<Vector3, Vector3> Around { get; private init; }

	/// <summary>
	/// Null where the environment's lights aren't in physical units.
	/// </summary>
	public static FrostbiteSkyLight Of( FrostbiteGameMount host, LevelEnvironment environment )
	{
		if ( !environment.Photometric ) return null;

		var rows = RowsOf( host, environment );
		var sky = rows is null ? Vector3.Zero : Irradiance( rows );

		var ground = Vector3.Zero;
		if ( environment.HasSkyBox )
		{
			// Its even sky only: its discs are beams for the bake, such as one through a hangar's mouth, not light from all round.
			var box = environment.SkyBoxSkyColor;
			if ( rows is null || Luminance( box ) > Luminance( sky ) )
			{
				sky = box;
				rows = Enumerable.Repeat( box, RowCount ).ToArray();
			}
			ground = environment.SkyBoxGroundColor;
		}
		float facing = MathF.Max( MathF.Sin( environment.SunRotationY * MathF.PI / 180f ), 0 );
		var bounce = (environment.SunColor * facing + sky) * environment.GroundAlbedo;
		if ( Luminance( bounce ) > Luminance( ground ) ) ground = bounce;

		// The scene's fog has the colours of its sky's cube, tinted: the gradient is in that already.
		var around = AroundOf( host, environment );
		Vector3? fog = around is not null && environment.FogFromGradient ? Vector3.One : null;
		if ( fog is null && environment.FogEnabled && environment.FogFromGradient && environment.SkyGradientTexture is { } gradientName
			&& host.LoadTexture( gradientName ) is { IsValid: true } gradient && ReadRow( gradient, 0.5f ) is { } horizon )
			fog = horizon * environment.SkyBrightness;

		return new FrostbiteSkyLight { Rows = rows ?? new Vector3[RowCount], Sky = sky, Ground = ground, Fog = fog, Around = around };
	}

	/// <summary>
	/// The panorama's light by elevation, zenith first, as bright as the sky draws it; null where there's none or its light isn't in physical units.
	/// </summary>
	public static Vector3[] RowsOf( FrostbiteGameMount host, LevelEnvironment environment ) =>
		environment is { Photometric: true, PanoramicTexture: { } name } ? ReadRows( host, name, WindowOf( environment ), environment.SkyBrightness ) : null;

	static Func<Vector3, Vector3> AroundOf( FrostbiteGameMount host, LevelEnvironment environment )
	{
		if ( !environment.SkyIsWhole ) return null;
		var picture = PictureOf( host, environment.SkyGradientTexture ) ?? PictureOf( host, environment.PanoramicTexture );
		if ( picture is null ) return null;
		var (turn, brightness) = (environment.PanoramicRotation, environment.SkyBrightness);
		// As the sky shader maps it.
		return way => picture.At( 0.5f + (MathF.Atan2( way.x, way.y ) - turn) / (2 * MathF.PI), MathF.Acos( Math.Clamp( way.z, -1, 1 ) ) / MathF.PI ) * brightness;
	}

	/// <summary>
	/// Reads what an environment's sky light needs of its panorama, which is among a level's largest textures. Touches nothing of
	/// the engine's, so it can run on any thread.
	/// </summary>
	public static void ReadAhead( FrostbiteGameMount host, LevelEnvironment environment )
	{
		if ( environment.Photometric && environment.PanoramicTexture is { } name ) _ = StoredRows( host, name, WindowOf( environment ) );
		if ( environment is { Photometric: true, SkyIsWhole: true } ) _ = PictureOf( host, environment.SkyGradientTexture );
	}

	// Textures' colours from their own data; null for one that isn't there or is in a format that isn't read.
	static readonly ConcurrentDictionary<(string Mount, string Name), Lazy<TexturePicture>> Pictures = new();

	static TexturePicture PictureOf( FrostbiteGameMount host, string name )
	{
		var db = host.Database;
		return name is null ? null : Pictures.GetOrAdd( (host.Ident, name), _ => new Lazy<TexturePicture>( () =>
		{
			try
			{
				if ( !db.Res.TryGetValue( name, out var res ) || db.ReadTexture( res ) is not { Type: TextureType.TT_2d } whole ) return null;
				var (header, data) = db.ReadOwnTexels( whole, whole.MipWithin( PictureSize ) );
				return TexturePicture.Of( header, data, PictureSize );
			}
			catch ( Exception ) { return null; }
		} ) ).Value;
	}

	// Panoramas' rows from their own data, by the window they're drawn through; null where it's in a format that isn't read.
	static readonly ConcurrentDictionary<(string Mount, string Name, Vector2 Window), Lazy<Vector3[]>> Stored = new();

	static Vector3[] StoredRows( FrostbiteGameMount host, string name, Vector2 window )
	{
		var db = host.Database;
		return Stored.GetOrAdd( (host.Ident, name, window), _ => new Lazy<Vector3[]>( () =>
		{
			try
			{
				if ( !db.Res.TryGetValue( name, out var res ) || db.ReadTexture( res ) is not { } whole ) return null;
				if ( whole.Format != TexFormat.BC6H )
					return PictureOf( host, name ) is { } picture ? ReadRows( down => picture.RowMean( down ), window, 1 ) : null;
				var (header, data) = db.ReadOwnTexels( whole, db.DrawnMip( name, whole ) );
				return ReadRows( down => TextureDecoder.RowMean( header, data, down ), window, 1 );
			}
			catch ( Exception ) { return null; }
		} ) ).Value;
	}

	static Vector2 WindowOf( LevelEnvironment environment ) => new( environment.PanoramicUV.z, environment.PanoramicUV.w );

	// Reading a row back from the graphics card unpacks the whole panorama for it, so they're taken from its data where they can be.
	static Vector3[] ReadRows( FrostbiteGameMount host, string name, Vector2 window, float brightness )
	{
		if ( StoredRows( host, name, window ) is { } stored ) return stored.Select( row => row * brightness ).ToArray();
		return host.LoadTexture( name ) is { IsValid: true } panorama ? ReadRows( panorama, window, brightness ) : null;
	}

	// The panorama's mean along each elevation, as bright as the sky draws it. Null when it can't be read back.
	static Vector3[] ReadRows( Texture panorama, Vector2 window, float brightness ) => ReadRows( down => ReadRow( panorama, down ), window, brightness );

	static Vector3[] ReadRows( Func<float, Vector3?> meanAt, Vector2 window, float brightness )
	{
		var rows = new Vector3[RowCount];
		for ( int i = 0; i < rows.Length; i++ )
		{
			// As the sky shader maps it: elevations, 1 straight up and 0 the horizon, run down the panorama from the window's highest.
			float elevation = 1 - (i + 0.5f) / rows.Length;
			if ( meanAt( (window.y - elevation) / MathF.Max( window.y - window.x, 1e-4f ) ) is not { } mean ) return null;
			rows[i] = mean * brightness;
		}
		return rows;
	}

	// The sky looking along direction, the horizon's below it.
	public static Vector3 Toward( Vector3[] rows, Vector3 direction )
	{
		float down = MathF.Acos( Math.Clamp( direction.z, 0, 1 ) ) / (MathF.PI / 2);
		return rows[Math.Min( (int)(down * rows.Length), rows.Length - 1 )];
	}

	// What the sky gives a surface facing up, as the uniform sky that would give the same: its rows weighted by cos sin.
	public static Vector3 Irradiance( Vector3[] rows )
	{
		Vector3 sum = Vector3.Zero;
		float weight = 0;
		for ( int i = 0; i < rows.Length; i++ )
		{
			float theta = (i + 0.5f) / rows.Length * MathF.PI / 2;
			float w = MathF.Cos( theta ) * MathF.Sin( theta );
			sum += rows[i] * w;
			weight += w;
		}
		return sum / weight;
	}

	static Vector3? ReadRow( Texture texture, float v )
	{
		var line = new float[texture.Width * 4];
		int y = Math.Min( (int)(Math.Clamp( v, 0, 1 ) * texture.Height), texture.Height - 1 );
		try { texture.GetPixels<float>( (0, y, texture.Width, 1), 0, 0, line.AsSpan(), ImageFormat.RGBA32323232F, (texture.Width, 1) ); }
		catch ( Exception ) { return null; }
		var sum = Vector3.Zero;
		for ( int x = 0; x < texture.Width; x++ ) sum += new Vector3( line[x * 4], line[x * 4 + 1], line[x * 4 + 2] );
		return sum / texture.Width;
	}

	static float Luminance( Vector3 c ) => c.x * 0.2126f + c.y * 0.7152f + c.z * 0.0722f;
}
