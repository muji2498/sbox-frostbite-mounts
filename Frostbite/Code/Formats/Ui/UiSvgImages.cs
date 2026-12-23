using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Frostbite.Ui;

/// <summary>
/// An SVG image asset (SvgImage), as the game keeps it: the drawing already parsed into shapes of cubic curves, the
/// layout of the nanosvg library's image. Icons are drawn with it.
/// </summary>
public sealed class UiSvgImage
{
	public string Name { get; init; }
	public Vector2 Size { get; init; }
	public List<UiSvgShape> Shapes { get; } = new();
}

public sealed class UiSvgShape
{
	/// <summary>Null where the shape isn't filled, or isn't stroked.</summary>
	public UiSvgPaint Fill { get; init; }
	public UiSvgPaint Stroke { get; init; }
	public float Opacity { get; init; }
	public float StrokeWidth { get; init; }
	/// <summary>0 butt, 1 round, 2 square.</summary>
	public int LineCap { get; init; }
	/// <summary>0 miter, 1 round, 2 bevel.</summary>
	public int LineJoin { get; init; }
	public bool EvenOdd { get; init; }
	public bool Visible { get; init; }
	public List<UiSvgPath> Paths { get; } = new();
}

/// <summary>A flat colour.</summary>
public sealed record UiSvgPaint( Color Color );

/// <summary>A start point, then three points a curve: two controls and where it ends.</summary>
public sealed record UiSvgPath( Vector2[] Points, bool Closed );

public static class UiSvgImages
{
	const int MaxCount = 1 << 20;

	/// <summary>Reads an image's resource; throws where it isn't laid out as one.</summary>
	public static UiSvgImage Read( string name, byte[] data )
	{
		int at = 0;
		byte Byte() => data[at++];
		uint UInt() { var v = BitConverter.ToUInt32( data, at ); at += 4; return v; }
		float Float() { var v = BitConverter.ToSingle( data, at ); at += 4; return v; }
		int Count()
		{
			uint n = UInt();
			return n <= MaxCount ? (int)n : throw new FormatException( $"{name}: a count of {n} at {at - 4}" );
		}

		var image = new UiSvgImage { Name = name, Size = new Vector2( Float(), Float() ) };
		int shapes = Count();
		for ( int s = 0; s < shapes; s++ )
		{
			UiSvgPaint fill = Paint(), stroke = Paint();
			float opacity = Float(), width = Float();
			// The dashes' offset and their eight lengths, then how many of them there are.
			at += 9 * 4 + 1;
			byte join = Byte(), cap = Byte(), rule = Byte(), flags = Byte();
			at += 4 * 4; // bounds
			var shape = new UiSvgShape { Fill = fill, Stroke = stroke, Opacity = opacity, StrokeWidth = width, LineJoin = join, LineCap = cap, EvenOdd = rule == 1, Visible = (flags & 1) != 0 };
			int paths = Count();
			for ( int p = 0; p < paths; p++ )
			{
				var points = new Vector2[Count()];
				for ( int i = 0; i < points.Length; i++ ) points[i] = new Vector2( Float(), Float() );
				shape.Paths.Add( new UiSvgPath( points, Byte() != 0 ) );
				at += 4 * 4; // bounds
			}
			image.Shapes.Add( shape );
		}
		if ( at != data.Length ) throw new FormatException( $"{name}: {data.Length - at} bytes past its shapes" );
		return image;

		// Nothing, or a colour with red in its lowest byte and alpha in its highest.
		UiSvgPaint Paint()
		{
			byte type = Byte();
			if ( type == 0 ) return null;
			if ( type != 1 ) throw new FormatException( $"{name}: paint type {type}" );
			uint c = UInt();
			return new UiSvgPaint( new Color( (c & 0xFF) / 255f, ((c >> 8) & 0xFF) / 255f, ((c >> 16) & 0xFF) / 255f, (c >> 24) / 255f ) );
		}
	}

	/// <summary>The image as an SVG document, <paramref name="padding"/> (left, top, right, bottom) of its own pixels left clear around it.</summary>
	public static string Svg( UiSvgImage image, Vector4 padding = default )
	{
		static string F( FormattableString s ) => s.ToString( CultureInfo.InvariantCulture );
		static string Rgb( Color c ) => F( $"rgb({(int)MathF.Round( c.r * 255 )},{(int)MathF.Round( c.g * 255 )},{(int)MathF.Round( c.b * 255 )})" );

		var svg = new StringBuilder( F( $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"{-padding.x} {-padding.y} {image.Size.x + padding.x + padding.z} {image.Size.y + padding.y + padding.w}\">" ) );
		foreach ( var shape in image.Shapes )
		{
			if ( !shape.Visible || (shape.Fill is null && shape.Stroke is null) ) continue;
			var d = new StringBuilder();
			foreach ( var path in shape.Paths )
			{
				var p = path.Points;
				if ( p.Length < 4 ) continue;
				d.Append( F( $"M{p[0].x} {p[0].y}" ) );
				for ( int i = 1; i + 2 < p.Length; i += 3 ) d.Append( F( $"C{p[i].x} {p[i].y} {p[i + 1].x} {p[i + 1].y} {p[i + 2].x} {p[i + 2].y}" ) );
				if ( path.Closed ) d.Append( 'Z' );
			}
			svg.Append( F( $"<path d=\"{d}\"" ) );
			svg.Append( shape.Fill is { } fill ? F( $" fill=\"{Rgb( fill.Color )}\" fill-opacity=\"{fill.Color.a * shape.Opacity}\" fill-rule=\"{(shape.EvenOdd ? "evenodd" : "nonzero")}\"" ) : " fill=\"none\"" );
			if ( shape.Stroke is { } stroke )
			{
				var cap = shape.LineCap switch { 1 => "round", 2 => "square", _ => "butt" };
				var join = shape.LineJoin switch { 1 => "round", 2 => "bevel", _ => "miter" };
				svg.Append( F( $" stroke=\"{Rgb( stroke.Color )}\" stroke-opacity=\"{stroke.Color.a * shape.Opacity}\" stroke-width=\"{shape.StrokeWidth}\" stroke-linecap=\"{cap}\" stroke-linejoin=\"{join}\"" ) );
			}
			svg.Append( "/>" );
		}
		return svg.Append( "</svg>" ).ToString();
	}
}
