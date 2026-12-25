using System;

namespace Frostbite.Resources;

/// <summary>
/// A texture's larger shapes in linear light, made on the CPU from one of its smaller mips.
/// </summary>
public sealed record TexturePicture( int Width, int Height, Vector3[] Colours )
{
	/// <summary>A picture of a texture from its first mip no wider than size; null for formats that aren't read.</summary>
	public static TexturePicture Of( TextureResource header, byte[] data, int size )
	{
		if ( header.Format == TexFormat.BC7 )
		{
			// Each block is one colour, the mean of those its texels lie between.
			if ( TextureDecoder.Endpoints( header, data, size ) is not var (each, blocks, ends) ) return null;
			int across = (Math.Max( 1, header.Width >> TextureDecoder.MipNoWider( header, size ) ) + 3) / 4;
			var means = new Vector3[blocks];
			for ( int i = 0; i < blocks * each; i++ ) means[i / each] += Linear( header, ends, i ) / each;
			return new TexturePicture( across, blocks / across, means );
		}
		if ( TextureDecoder.Decode( header, data, size ) is not var (width, height, rgba) ) return null;
		var colours = new Vector3[width * height];
		for ( int i = 0; i < colours.Length; i++ ) colours[i] = Linear( header, rgba, i );
		return new TexturePicture( width, height, colours );
	}

	static Vector3 Linear( TextureResource header, float[] rgba, int at )
	{
		var colour = new Vector3( rgba[at * 4], rgba[at * 4 + 1], rgba[at * 4 + 2] );
		return header.IsSrgb ? new Vector3( TextureDecoder.SrgbToLinear( colour.x ), TextureDecoder.SrgbToLinear( colour.y ), TextureDecoder.SrgbToLinear( colour.z ) ) : colour;
	}

	/// <summary>The mean colour of the row some way (0 to 1) down it.</summary>
	public Vector3 RowMean( float down )
	{
		int row = Math.Clamp( (int)(down * Height), 0, Height - 1 );
		var sum = Vector3.Zero;
		for ( int x = 0; x < Width; x++ ) sum += Colours[row * Width + x];
		return sum / Width;
	}

	/// <summary>The colour at a place in it, which goes on round from one side to the other and stops at its top and bottom.</summary>
	public Vector3 At( float u, float v )
	{
		float x = (u - MathF.Floor( u )) * Width - 0.5f, y = Math.Clamp( v * Height - 0.5f, 0, Height - 1 );
		int left = (int)MathF.Floor( x ), top = (int)y, below = Math.Min( top + 1, Height - 1 );
		Vector3 Texel( int across, int row ) => Colours[row * Width + (across + Width) % Width];
		Vector3 Row( int row ) => Texel( left, row ) + (Texel( left + 1, row ) - Texel( left, row )) * (x - left);
		return Row( top ) + (Row( below ) - Row( top )) * (y - top);
	}
}
