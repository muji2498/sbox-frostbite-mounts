using System;
using System.Collections.Concurrent;
using Frostbite.Resources;

namespace FrostbiteMounts;

/// <summary>
/// Loads a Frostbite texture resource.
/// </summary>
sealed class FrostbiteTextureLoader( string name ) : ResourceLoader<FrostbiteGameMount>
{
	public string AssetName { get; } = name;
	internal static readonly ConcurrentDictionary<(string Mount, string Name), bool> Masks = new();
	internal static readonly ConcurrentDictionary<(string Mount, string Name), bool> Blue = new();
	internal static readonly ConcurrentDictionary<(string Mount, string Name), TextureStats.PackedSnow> PackedSnow = new();

	internal static readonly ConcurrentDictionary<(string Mount, string Name), bool> Arrays = new();

	protected override object Load() => LiveResources.Get( Path, Read );

	Texture Read()
	{
		var db = Host.Database;
		if ( db is null || !db.Res.TryGetValue( AssetName, out var res ) )
		{
			Log.Warning( $"{Host.Title}: texture {AssetName} asked for {(db is null ? "before the game was read" : "but the game has no such texture")}" );
			return null;
		}

		try
		{
			long t = System.Diagnostics.Stopwatch.GetTimestamp();
			var whole = db.ReadTexture( res );
			var (header, data) = db.ReadTexels( whole, db.DrawnMip( AssetName, whole ) );
			if ( data is null ) Log.Warning( $"{Host.Title}: texture {AssetName}'s pixels (chunk {header.ChunkId}) weren't found" );
			LoadProfile.Add( "texture read", t ); t = System.Diagnostics.Stopwatch.GetTimestamp();
			Masks[(Host.Ident, AssetName)] = TextureStats.LooksLikeMask( header, data );
			Blue[(Host.Ident, AssetName)] = TextureStats.LooksBlue( header, data );
			PackedSnow[(Host.Ident, AssetName)] = TextureStats.PackedSnowOf( AssetName, header, data );
			LoadProfile.Add( "texture stats", t ); t = System.Diagnostics.Stopwatch.GetTimestamp();
			if ( header.Type == TextureType.TT_2dArray ) Arrays[(Host.Ident, AssetName)] = true;
			var texture = CreateTexture( header, data, Path, db.Conventions.MaxSizeFor( AssetName ) );
			LoadProfile.Add( "texture create", t );
			return texture;
		}
		catch ( Exception e )
		{
			Log.Warning( $"{Host.Title}: failed to load texture {AssetName}: {e.Message}" );
			return null;
		}
	}

	internal static ImageFormat MapFormat( TexFormat format ) => format switch
	{
		TexFormat.BC1 => ImageFormat.DXT1,
		TexFormat.BC2 => ImageFormat.DXT3,
		TexFormat.BC3 => ImageFormat.DXT5,
		TexFormat.BC4 => ImageFormat.ATI1N,
		TexFormat.BC5 => ImageFormat.ATI2N,
		TexFormat.BC6H => ImageFormat.BC6H,
		TexFormat.BC7 => ImageFormat.BC7,
		TexFormat.RGBA8 => ImageFormat.RGBA8888,
		TexFormat.BGRA8 => ImageFormat.BGRA8888,
		TexFormat.RGBA16F => ImageFormat.RGBA16161616F,
		TexFormat.RGBA32F => ImageFormat.RGBA32323232F,
		TexFormat.R32F => ImageFormat.R32F,
		// Unpacked: the engine has no format like it.
		TexFormat.RGB9E5 => ImageFormat.RGBA16161616F,
		TexFormat.R8 => ImageFormat.I8,
		TexFormat.R16 => ImageFormat.R16,
		_ => ImageFormat.None,
	};

	// The way a texel of a cube faces, by its face and its place on it from -1 to 1.
	static Vector3 CubeDirection( int face, float u, float v ) => face switch
	{
		0 => new Vector3( 1, -v, -u ),
		1 => new Vector3( -1, -v, u ),
		2 => new Vector3( u, 1, v ),
		3 => new Vector3( u, -1, -v ),
		4 => new Vector3( u, -v, 1 ),
		_ => new Vector3( -u, -v, -1 ),
	};

	static (int Face, float U, float V) CubePlace( Vector3 d )
	{
		var a = d.Abs();
		if ( a.x >= a.y && a.x >= a.z ) return d.x > 0 ? (0, -d.z / a.x, -d.y / a.x) : (1, d.z / a.x, -d.y / a.x);
		if ( a.y >= a.z ) return d.y > 0 ? (2, d.x / a.y, d.z / a.y) : (3, d.x / a.y, -d.z / a.y);
		return d.z > 0 ? (4, d.x / a.z, -d.y / a.z) : (5, -d.x / a.z, -d.y / a.z);
	}

	// What a room reflects: a cube of light, its faces turned from the game's axes to the engine's. The game keeps a face's mips
	// together, largest first; the engine wants a mip's faces together, smallest first.
	static Texture CreateReflection( TextureResource header, byte[] data, string name )
	{
		const int Faces = 6, Texel = 4, Channels = 4;
		int width = header.Width, mips = Math.Max( 1, (int)header.MipCount ), perFace = 0;
		var starts = new int[mips];
		for ( int m = 0; m < mips; m++ )
		{
			starts[m] = perFace;
			int w = Math.Max( 1, width >> m );
			perFace += w * w * Texel;
		}
		if ( width != header.Height || perFace * Faces > data.Length ) return null;

		var light = new ushort[perFace / Texel * Faces * Channels];
		int to = 0;
		for ( int m = mips - 1; m >= 0; m-- )
		{
			int w = Math.Max( 1, width >> m );
			for ( int face = 0; face < Faces; face++ )
				for ( int y = 0; y < w; y++ )
					for ( int x = 0; x < w; x++, to += Channels )
					{
						var way = CubeDirection( face, (x + 0.5f) / w * 2 - 1, (y + 0.5f) / w * 2 - 1 );
						var (from, u, v) = CubePlace( new Vector3( way.y, way.z, way.x ) );
						int fx = Math.Clamp( (int)((u + 1) / 2 * w), 0, w - 1 ), fy = Math.Clamp( (int)((v + 1) / 2 * w), 0, w - 1 );
						Unpack( BitConverter.ToUInt32( data, from * perFace + starts[m] + (fy * w + fx) * Texel ), light, to );
					}
		}
		return Texture.CreateCube( width, width, ImageFormat.RGBA16161616F )
			.WithName( name )
			.WithMips( mips )
			.WithStaticUsage()
			.WithData( Bytes( light ) )
			.Finish();
	}

	// RGB9E5: nine bits for each colour, and an exponent they share.
	static void Unpack( uint packed, ushort[] light, int to )
	{
		float scale = MathF.Pow( 2, (int)(packed >> 27) - 24 );
		light[to] = BitConverter.HalfToUInt16Bits( (Half)((packed & 511) * scale) );
		light[to + 1] = BitConverter.HalfToUInt16Bits( (Half)((packed >> 9 & 511) * scale) );
		light[to + 2] = BitConverter.HalfToUInt16Bits( (Half)((packed >> 18 & 511) * scale) );
		light[to + 3] = BitConverter.HalfToUInt16Bits( Half.One );
	}

	static byte[] Unpack( byte[] texels )
	{
		var light = new ushort[texels.Length / sizeof( uint ) * 4];
		for ( int i = 0; i < light.Length; i += 4 ) Unpack( BitConverter.ToUInt32( texels, i ), light, i );
		return Bytes( light );
	}

	static byte[] Bytes( ushort[] light )
	{
		var bytes = new byte[light.Length * sizeof( ushort )];
		Buffer.BlockCopy( light, 0, bytes, 0, bytes.Length );
		return bytes;
	}

	internal static Texture CreateTexture( TextureResource header, byte[] data, string name, int maxSize = int.MaxValue )
	{
		if ( data is null ) return null;

		if ( header.Type == TextureType.TT_Cube && header.Format == TexFormat.RGB9E5 ) return CreateReflection( header, data, name );

		// Only 2D textures and arrays of them: other cubemaps and volumes are lighting data.
		if ( header.Type is not (TextureType.TT_2d or TextureType.TT_2dArray) ) return null;

		var format = MapFormat( header.Format );
		if ( format == ImageFormat.None )
		{
			Log.Trace( $"Frostbite: unsupported texture format {header.FormatName} ({header.PixelFormat}) for {name}" );
			return null;
		}

		int mipCount = Math.Max( 1, (int)header.MipCount );

		// Frostbite stores mips largest first; work out where each one starts.
		var offsets = new int[mipCount];
		var sizes = new int[mipCount];
		int offset = 0;
		for ( int i = 0; i < mipCount; i++ )
		{
			int w = Math.Max( 1, header.Width >> i );
			int h = Math.Max( 1, header.Height >> i );
			int size = TextureResource.MipSize( header.Format, w, h ) * header.Layers;
			offsets[i] = offset;
			sizes[i] = size;
			offset += size;
		}

		// Truncated chunk: drop the mips we don't have.
		while ( mipCount > 1 && offsets[mipCount - 1] + sizes[mipCount - 1] > data.Length )
			mipCount--;
		if ( sizes[0] > data.Length ) return null;

		// Bigger than a square of the size allowed: start from a smaller mip. A long strip, a line of text say, keeps its height.
		int top = 0;
		while ( top < mipCount - 1 && (long)(header.Width >> top) * (header.Height >> top) > (long)maxSize * maxSize ) top++;

		// The engine wants the smallest mip first.
		var packed = new byte[offsets[mipCount - 1] + sizes[mipCount - 1] - offsets[top]];
		int dst = 0;
		for ( int i = mipCount - 1; i >= top; i-- )
		{
			Buffer.BlockCopy( data, offsets[i], packed, dst, sizes[i] );
			dst += sizes[i];
		}
		if ( header.Format == TexFormat.RGB9E5 ) packed = Unpack( packed );

		int width = Math.Max( 1, header.Width >> top ), height = Math.Max( 1, header.Height >> top );
		if ( header.Type == TextureType.TT_2dArray )
			return Texture.CreateArray( width, height, header.Layers, format )
				.WithName( name )
				.WithMips( mipCount - top )
				.WithStaticUsage()
				.WithData( packed )
				.Finish();

		return Texture.Create( width, height, format )
			.WithName( name )
			.WithMips( mipCount - top )
			.WithStaticUsage()
			.WithData( packed )
			.Finish();
	}
}
