using System;

namespace Frostbite.Resources;

/// <summary>
/// Rough colour statistics of a block-compressed texture.
/// </summary>
public static class TextureStats
{
	public static float? Saturation( TextureResource header, byte[] data ) => Measure( header, data, Saturation565 );

	// A blend mask is nearly all pure colours; a painted colour map, even a saturated one, is not.
	public static float? Purity( TextureResource header, byte[] data ) => Measure( header, data, Pure565 );

	public static bool LooksLikeMask( TextureResource header, byte[] data ) => Saturation( header, data ) is > 0.75f && Purity( header, data ) is >= 0.45f;

	// A layered rock shader's packed mask is mostly blue-cyan; a rock's colour never is.
	public static bool LooksBlue( TextureResource header, byte[] data ) =>
		Saturation( header, data ) is > 0.4f && Mean( header, data ) is { } m && m.B - m.R > 0.25f;

	public enum PackedSnow { None, RedGreen, Red }

	public static PackedSnow PackedSnowOf( string name, TextureResource header, byte[] data )
	{
		if ( !name.Contains( "snow", StringComparison.OrdinalIgnoreCase ) || name.Contains( "mask", StringComparison.OrdinalIgnoreCase )
			|| Mean( header, data ) is not { } m ) return PackedSnow.None;
		if ( m.B < 0.3f && m.R > 0.45f && m.G > 0.45f ) return PackedSnow.RedGreen;
		if ( m.R > 0.6f && m.G < 0.35f && m.B > 0.4f ) return PackedSnow.Red;
		return PackedSnow.None;
	}

	public static (float R, float G, float B)? Mean( TextureResource header, byte[] data )
	{
		var r = Measure( header, data, c => ((c >> 11) & 31) / 31f );
		var g = Measure( header, data, c => ((c >> 5) & 63) / 63f );
		var b = Measure( header, data, c => (c & 31) / 31f );
		return r is null ? null : (r.Value, g.Value, b.Value);
	}

	// A painted colour map's channels all follow its brightness; a map packing separate masks doesn't.
	public static float? Correlation( TextureResource header, byte[] data )
	{
		var colours = Endpoints( header, data );
		if ( colours is null || colours.Count < 8 ) return null;
		int n = colours.Count;
		var ch = new double[3][];
		for ( int c = 0; c < 3; c++ ) ch[c] = new double[n];
		for ( int i = 0; i < n; i++ )
		{
			ushort v = colours[i];
			ch[0][i] = ((v >> 11) & 31) / 31.0; ch[1][i] = ((v >> 5) & 63) / 63.0; ch[2][i] = (v & 31) / 31.0;
		}
		var mean = new double[3]; var sd = new double[3];
		for ( int c = 0; c < 3; c++ )
		{
			double m = 0; foreach ( var x in ch[c] ) m += x; m /= n;
			double q = 0; foreach ( var x in ch[c] ) q += (x - m) * (x - m);
			mean[c] = m; sd[c] = Math.Sqrt( q / n );
		}
		float? least = null;
		for ( int a = 0; a < 3; a++ )
			for ( int b = a + 1; b < 3; b++ )
			{
				// A channel that barely changes says nothing either way.
				if ( sd[a] < 0.03 || sd[b] < 0.03 ) continue;
				double cov = 0;
				for ( int i = 0; i < n; i++ ) cov += (ch[a][i] - mean[a]) * (ch[b][i] - mean[b]);
				float r = (float)(cov / n / (sd[a] * sd[b]));
				if ( least is null || r < least ) least = r;
			}
		return least;
	}

	public static bool LooksPacked( TextureResource header, byte[] data ) => Correlation( header, data ) is < 0.5f;

	static System.Collections.Generic.List<ushort> Endpoints( TextureResource header, byte[] data )
	{
		var list = new System.Collections.Generic.List<ushort>();
		return Walk( header, data, c => { list.Add( c ); return 0; } ) is null ? null : list;
	}

	static float? Measure( TextureResource header, byte[] data, Func<ushort, float> measure ) => Walk( header, data, measure );

	static float? Walk( TextureResource header, byte[] data, Func<ushort, float> measure )
	{
		int colourAt = header.Format switch { TexFormat.BC1 => 0, TexFormat.BC2 or TexFormat.BC3 => 8, _ => -1 };
		if ( colourAt < 0 || data is null ) return null;
		int blockBytes = header.Format == TexFormat.BC1 ? 8 : 16;

		int offset = 0, mip = 0;
		int mips = Math.Max( 1, (int)header.MipCount );
		while ( mip < mips - 1 && Math.Max( header.Width >> mip, header.Height >> mip ) > 32 )
		{
			offset += TextureResource.MipSize( header.Format, Math.Max( 1, header.Width >> mip ), Math.Max( 1, header.Height >> mip ) );
			mip++;
		}
		int size = TextureResource.MipSize( header.Format, Math.Max( 1, header.Width >> mip ), Math.Max( 1, header.Height >> mip ) );
		if ( offset + size > data.Length ) return null;

		double total = 0;
		int blocks = size / blockBytes;
		for ( int b = 0; b < blocks; b++ )
		{
			int at = offset + b * blockBytes + colourAt;
			total += (measure( BitConverter.ToUInt16( data, at ) ) + measure( BitConverter.ToUInt16( data, at + 2 ) )) / 2;
		}
		return blocks > 0 ? (float)(total / blocks) : null;
	}

	static float Pure565( ushort c )
	{
		float r = ((c >> 11) & 31) / 31f, g = ((c >> 5) & 63) / 63f, b = (c & 31) / 31f;
		static bool Extreme( float v ) => v < 0.15f || v > 0.85f;
		return Extreme( r ) && Extreme( g ) && Extreme( b ) ? 1 : 0;
	}

	static float Saturation565( ushort c )
	{
		float r = ((c >> 11) & 31) / 31f, g = ((c >> 5) & 63) / 63f, b = (c & 31) / 31f;
		float max = Math.Max( r, Math.Max( g, b ) ), min = Math.Min( r, Math.Min( g, b ) );
		return max > 0.05f ? (max - min) / max : 0;
	}
}
