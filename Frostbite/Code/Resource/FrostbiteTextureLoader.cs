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
			var header = db.ReadTexture( res );
			var data = db.GetChunkData( header.ChunkId );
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
		TexFormat.R8 => ImageFormat.I8,
		_ => ImageFormat.None,
	};

	internal static Texture CreateTexture( TextureResource header, byte[] data, string name, int maxSize = int.MaxValue )
	{
		if ( data is null ) return null;

		// Only 2D textures and arrays of them: cubemaps and volumes are lighting data.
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
