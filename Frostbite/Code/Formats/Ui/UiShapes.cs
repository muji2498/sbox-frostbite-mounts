using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Text;
using Frostbite.Ebx;

namespace Frostbite.Ui;

/// <summary>
/// A vector shape asset: paths in its own layout rect, each filled or stroked, as a game's HUD draws its crosshairs and
/// frames without bitmaps.
/// </summary>
public sealed class UiVectorShape
{
	public string Name { get; init; }
	/// <summary>Left, top, width and height of the area its paths are laid out in.</summary>
	public Vector4 LayoutRect { get; init; }
	public List<UiVectorPath> Paths { get; } = new();
}

/// <summary>One path of a vector shape and how it's drawn.</summary>
public sealed class UiVectorPath
{
	public Color Color { get; init; } = Color.White;
	public List<UiPathCorner> Corners { get; } = new();
	/// <summary>Holes cut from a filled path.</summary>
	public List<List<UiPathCorner>> Holes { get; } = new();
	/// <summary>The engine's own triangles of the path: points and their colours, three indices a triangle.</summary>
	public List<Vector2> Triangles { get; } = new();
	public List<Color> TriangleColors { get; } = new();
	public List<int> TriangleIndices { get; } = new();
	public int DrawStyle { get; init; }
	public float LineWidth { get; init; }
	public float InnerWidth { get; init; }
	public float OuterWidth { get; init; }
	public bool SeparateWidths { get; init; }
	public int StartCap { get; init; }
	public int EndCap { get; init; }
}

/// <summary>
/// A corner of a path: where it is, its own colour, the radius of the arc that runs to it from the corner before (0 for
/// a straight line, positive bending anticlockwise on screen and negative clockwise), and the share of the growth across and down
/// it moves by when the shape is drawn bigger than its layout rect without being scaled (0 stays, 1 moves all of it).
/// </summary>
public readonly record struct UiPathCorner( Vector2 Position, Color Color, int Type, float Radius, Vector2 Expansion = default );

/// <summary>
/// What a shape element draws beyond its rect and colour: a shape asset (repeated round a centre), a rectangle, or a line.
/// </summary>
public sealed record UiShapeElement
{
	/// <summary>The vector shape asset drawn into the element.</summary>
	public string Shape { get; init; }
	/// <summary>The shape kept to its own aspect, centred in the element, rather than stretched to fill it.</summary>
	public bool KeepsAspect { get; init; } = true;
	/// <summary>Copies of the shape repeated round the element's centre, beside the first: 0 for one shape.</summary>
	public int Copies { get; init; }
	/// <summary>Degrees clockwise from up where the first copy stands, and between copies.</summary>
	public float StartAngle { get; init; }
	public float StepAngle { get; init; }
	/// <summary>The copies' distance from the centre.</summary>
	public float Spacing { get; init; }
	/// <summary>Each copy turned to face out along its angle.</summary>
	public bool TurnsCopies { get; init; }
	public bool Repeats { get; init; }
	/// <summary>The shape is grown to the element by moving its corners as their expansion says, not scaled: a frame keeps its corners.</summary>
	public bool Expands { get; init; }

	/// <summary>How a rectangle or polygon is drawn: 0 outlined, 1 filled, 2 as glass, blurring what's behind it.</summary>
	public int FillMode { get; init; }
	public bool IsRectangle { get; init; }
	public float CornerRadius { get; init; }
	/// <summary>A rectangle's corner rounding: top left, top right, bottom right, bottom left.</summary>
	public Vector4 CornerRadii { get; init; }

	/// <summary>A regular polygon or circle: number of sides (0 for a circle), filled or stroked, and radial progress.</summary>
	public bool IsPolygon { get; init; }
	public bool IsCircle { get; init; }
	public int Sides { get; init; }
	/// <summary>A polygon's own distance from its middle to its corners; 0 for one that fits its element.</summary>
	public float Radius { get; init; }
	public bool PolygonFilled { get; init; }
	public bool PolygonRotated { get; init; }
	/// <summary>Where its progress runs clockwise from, in degrees anticlockwise from the right: 90 is the top.</summary>
	public float ProgressStartAngle { get; init; }
	public bool ProgressReverse { get; init; }

	/// <summary>A line's points, width, dashes and the share of its length drawn.</summary>
	public bool IsLine { get; init; }
	public List<Vector2> Points { get; init; } = new();
	public float LineWidth { get; init; }
	public float DashWidth { get; init; }
	public float DashGap { get; init; }
	public int DashType { get; init; }
	public float Progress { get; init; } = 1;

	/// <summary>Drawn over a blur of what's behind it at this lightness, not in its colour: NaN for none.</summary>
	public float BlurLightness { get; init; } = float.NaN;
}

public static class UiShapes
{
	/// <summary>A vector shape asset's paths; null where the root isn't one.</summary>
	public static UiVectorShape Read( EbxObject root )
	{
		if ( root is null || root["Shapes"] is not List<object> shapes ) return null;
		var rect = root.GetObject( "LayoutRect" );
		var shape = new UiVectorShape
		{
			Name = root.Get<string>( "Name" ),
			LayoutRect = rect is null ? default : new Vector4( Number( rect["x"] ), Number( rect["y"] ), Number( rect["z"] ), Number( rect["w"] ) ),
		};
		foreach ( var s in shapes.Select( EbxObject.From ) )
		{
			if ( s is null ) continue;
			var path = new UiVectorPath
			{
				Color = Rgb( s.GetObject( "Color" ), Number( s["Alpha"], 1 ) ),
				DrawStyle = (int)Number( s["DrawStyle"] ),
				LineWidth = Number( s["LineWidth"] ),
				InnerWidth = Number( s["InnerWidth"] ),
				OuterWidth = Number( s["OuterWidth"] ),
				SeparateWidths = s.Get( "SpecifyInnerOuterWidths", false ),
				StartCap = (int)Number( s["StartCapType"] ),
				EndCap = (int)Number( s["EndCapType"] ),
			};
			path.Corners.AddRange( Corners( s.GetObject( "Path" ) ) );
			foreach ( var hole in s.GetArray( "InnerPaths" ).Select( EbxObject.From ) )
				if ( hole is not null ) path.Holes.Add( Corners( hole ).ToList() );
			foreach ( var p in s.GetArray( "TriangulatedPoints" ).Select( EbxObject.From ) )
				path.Triangles.Add( new Vector2( Number( p?["x"] ), Number( p?["y"] ) ) );
			foreach ( var c in s.GetArray( "TriangulatedColors" ).Select( EbxObject.From ) )
				path.TriangleColors.Add( c is null ? Color.White : new Color( Number( c["x"], 1 ), Number( c["y"], 1 ), Number( c["z"], 1 ), Number( c["w"], 1 ) ) );
			foreach ( var i in s.GetArray( "TriangulatedIndices" ) )
				path.TriangleIndices.Add( (int)Number( i ) );
			shape.Paths.Add( path );
		}
		return shape;
	}

	static IEnumerable<UiPathCorner> Corners( EbxObject path )
	{
		foreach ( var c in path?.GetArray( "Corners" ).Select( EbxObject.From ) ?? Enumerable.Empty<EbxObject>() )
		{
			if ( c is null ) continue;
			var at = c.GetObject( "Position" );
			var grows = c.GetObject( "Expansion" );
			yield return new UiPathCorner( new Vector2( Number( at?["x"] ), Number( at?["y"] ) ), Rgb( c.GetObject( "Color" ), Number( c["Alpha"], 1 ) ),
				(int)Number( c["CornerType"] ), Number( c["Radius"] ), new Vector2( Number( grows?["x"] ), Number( grows?["y"] ) ) );
		}
	}

	static Color Rgb( EbxObject c, float alpha ) =>
		c is null ? new Color( 1, 1, 1, alpha ) : new Color( Number( c["x"], 1 ), Number( c["y"], 1 ), Number( c["z"], 1 ), alpha );

	/// <summary>
	/// The shape as an SVG document over its layout rect: draw style 2 fills its path (its holes cut out), 1 strokes it
	/// closed, 0 strokes it open.
	/// Drawn into <paramref name="targetSize"/> where one is given: stretched to it when <paramref name="keepsAspect"/> is
	/// false, or, when <paramref name="expands"/>, at its own scale with each corner moved by its share of the difference.
	/// Coordinates are mapped to the target directly, so rasterizers that ignore preserveAspectRatio still draw it so;
	/// a target drawn to is <paramref name="bleed"/> bigger on every side, for strokes along its edges.
	/// </summary>
	public static string Svg( UiVectorShape shape, bool keepsAspect = true, Vector2? targetSize = null, bool expands = false, float bleed = 0 )
	{
		var (paths, area) = Paths( shape, keepsAspect, targetSize, expands, bleed );
		var aspect = keepsAspect ? "" : " preserveAspectRatio=\"none\"";
		return Invariant( $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"{area.x} {area.y} {area.z} {area.w}\"{aspect}>{paths}</svg>" );
	}

	/// <summary>
	/// Copies of a shape in one SVG document of a size, each about its own centre, turned clockwise by its degrees and
	/// drawn into <paramref name="copySize"/> as <see cref="Svg"/> draws one.
	/// </summary>
	public static string CopiesSvg( UiVectorShape shape, Vector2 size, IEnumerable<(Vector2 Centre, float Degrees)> copies, Vector2 copySize, bool keepsAspect = true, bool expands = false )
	{
		var (paths, area) = Paths( shape, keepsAspect, copySize, expands, 0 );
		float scale = MathF.Min( copySize.x / area.z, copySize.y / area.w );
		var svg = new StringBuilder( Invariant( $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {size.x} {size.y}\">" ) );
		foreach ( var (centre, degrees) in copies )
			svg.Append( Invariant( $"<g transform=\"translate({centre.x} {centre.y}) rotate({degrees}) scale({scale}) translate({-area.x - area.z * 0.5f} {-area.y - area.w * 0.5f})\">{paths}</g>" ) );
		return svg.Append( "</svg>" ).ToString();
	}

	// A shape's paths as SVG elements, and the area they're laid out in: left, top, width and height.
	static (string Paths, Vector4 Area) Paths( UiVectorShape shape, bool keepsAspect, Vector2? targetSize, bool expands, float bleed )
	{
		var r = shape.LayoutRect;
		float rw = MathF.Max( r.z, 1e-3f ), rh = MathF.Max( r.w, 1e-3f );
		bool sized = targetSize is { x: > 0, y: > 0 };
		bool grow = expands && sized;
		bool stretch = !grow && !keepsAspect && sized;
		var target = sized ? targetSize.Value : new Vector2( rw, rh );
		var growth = target - new Vector2( rw, rh );
		float sx = stretch ? target.x / rw : 1f;
		float sy = stretch ? target.y / rh : 1f;
		bool mapped = grow || stretch;
		if ( !mapped ) bleed = 0;
		float vx = mapped ? -bleed : r.x, vy = mapped ? -bleed : r.y;
		float vw = mapped ? target.x + bleed * 2 : rw, vh = mapped ? target.y + bleed * 2 : rh;
		Vector2 Map( UiPathCorner c ) => grow ? c.Position - new Vector2( r.x, r.y ) + c.Expansion * growth
			: stretch ? new Vector2( (c.Position.x - r.x) * sx, (c.Position.y - r.y) * sy ) : c.Position;

		// A stroke is drawn at least a pixel of the target wide, as the engine draws its hairlines.
		float pixel = mapped ? 1 : sized ? MathF.Max( rw / target.x, rh / target.y ) : 0;
		var scale = new Vector2( sx, sy );
		var svg = new StringBuilder();
		foreach ( var p in shape.Paths )
		{
			if ( p.Corners.Count < 2 ) continue;
			bool fill = p.DrawStyle == 2, closed = p.DrawStyle != 0;
			var d = new StringBuilder( PathData( p.Corners, closed, Map, scale ) );
			if ( fill ) foreach ( var hole in p.Holes ) if ( hole.Count > 2 ) d.Append( ' ' ).Append( PathData( hole, true, Map, scale ) );
			float width = MathF.Max( p.SeparateWidths ? p.InnerWidth + p.OuterWidth : p.LineWidth, pixel );
			var color = Css( p.Color );
			if ( fill )
				svg.Append( Invariant( $"<path d=\"{d}\" fill=\"{color.Rgb}\" fill-opacity=\"{color.Alpha}\" fill-rule=\"evenodd\"/>" ) );
			// A hairline drawn as a fill, such as a cross of two lines, is drawn up to a pixel alike.
			float thick = fill && p.LineWidth <= 0 ? Thickness( p.Corners, Map, scale ) : pixel, thin = thick < pixel * 0.5f ? pixel - thick : 0;
			if ( thin > 0 ) width = thin;
			if ( !fill || p.LineWidth > 0 || thin > 0 )
			{
				if ( width <= 0 ) continue;
				var cap = (fill ? 0 : p.StartCap) switch { 1 => "square", 2 => "round", _ => "butt" };
				svg.Append( Invariant( $"<path d=\"{d}\" fill=\"none\" stroke=\"{color.Rgb}\" stroke-opacity=\"{color.Alpha}\" stroke-width=\"{width}\" stroke-linecap=\"{cap}\" stroke-linejoin=\"miter\"/>" ) );
			}
		}
		return (svg.ToString(), new Vector4( vx, vy, vw, vh ));
	}

	// About how thick a closed path is: what a long bar of its area and perimeter would be.
	static float Thickness( IReadOnlyList<UiPathCorner> corners, Func<UiPathCorner, Vector2> map, Vector2 scale )
	{
		float area = 0, perimeter = 0;
		for ( int i = 0; i < corners.Count; i++ )
		{
			Vector2 a = map( corners[i] ), b = map( corners[(i + 1) % corners.Count] );
			area += a.x * b.y - b.x * a.y;
			float chord = (b - a).Length;
			perimeter += chord;
			// An arc adds, or takes, the sliver between it and the straight line.
			float radius = corners[(i + 1) % corners.Count].Radius * MathF.Sqrt( scale.x * scale.y );
			if ( radius == 0 ) continue;
			float turn = 2 * MathF.Asin( MathF.Min( chord * 0.5f / MathF.Abs( radius ), 1 ) );
			area -= MathF.Sign( radius ) * radius * radius * (turn - MathF.Sin( turn ));
		}
		return perimeter > 0 ? MathF.Abs( area ) / perimeter : 0;
	}

	/// <summary>How far a shape's strokes reach past its paths, in the pixels it's drawn in when grown or stretched to a target.</summary>
	public static float Bleed( UiVectorShape shape ) =>
		MathF.Ceiling( shape.Paths.Where( p => p.DrawStyle != 2 || p.LineWidth > 0 )
			.Select( p => MathF.Max( p.SeparateWidths ? p.InnerWidth + p.OuterWidth : p.LineWidth, 1 ) * 0.5f ).DefaultIfEmpty( 0 ).Max() );

	/// <summary>
	/// A line element as an SVG document over its rect: its points stroked at its width, dashed where it is, and cut to
	/// the share of its length its progress draws; and the area it covers, left, top, width and height in the rect's
	/// pixels, past the rect where its width spills over. Its points are scaled by <paramref name="stretch"/> where given,
	/// and it's dashed so many times along its length where <paramref name="dashes"/> says how many, its gaps kept.
	/// </summary>
	public static (string Svg, Vector4 Area) LineSvg( UiShapeElement line, Vector2 size, Color color, Vector2? stretch = null, float? dashes = null )
	{
		var scale = stretch ?? Vector2.One;
		var points = line.Points.Count >= 2 ? line.Points.Select( p => p * scale ).ToList() : new List<Vector2> { new( 0, size.y * 0.5f ), new( size.x, size.y * 0.5f ) };
		float pad = line.LineWidth * 0.5f;
		float top = MathF.Min( 0, points.Min( p => p.y ) - pad ), bottom = MathF.Max( size.y, points.Max( p => p.y ) + pad );
		float left = MathF.Min( 0, points.Min( p => p.x ) - pad ), right = MathF.Max( size.x, points.Max( p => p.x ) + pad );
		float length = 0;
		for ( int i = 1; i < points.Count; i++ ) length += (points[i] - points[i - 1]).Length;
		var drawn = new StringBuilder();
		float dash = dashes is > 0 ? MathF.Max( length / dashes.Value - line.DashGap, 0.1f ) : line.DashWidth;
		var dashed = line.DashType != 0 && dash > 0 ? Invariant( $" stroke-dasharray=\"{dash} {line.DashGap}\"" ) : "";
		// The drawn share as a dash of that length, after any of its own dashes are applied by a mask.
		float shown = Math.Clamp( line.Progress, 0, 1 ) * length;
		var c = Css( color );
		var d = string.Join( " ", points.Select( ( p, i ) => Invariant( $"{(i == 0 ? "M" : "L")}{p.x} {p.y}" ) ) );
		drawn.Append( Invariant( $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"{left} {top} {MathF.Max( right - left, 1e-3f )} {MathF.Max( bottom - top, 1e-3f )}\">" ) );
		if ( dashed.Length > 0 && shown < length )
		{
			drawn.Append( Invariant( $"<mask id=\"p\"><path d=\"{d}\" fill=\"none\" stroke=\"white\" stroke-width=\"{line.LineWidth + 2}\" stroke-dasharray=\"{shown} {length + 1}\"/></mask>" ) );
			drawn.Append( Invariant( $"<path d=\"{d}\" fill=\"none\" stroke=\"{c.Rgb}\" stroke-opacity=\"{c.Alpha}\" stroke-width=\"{line.LineWidth}\"{dashed} mask=\"url(#p)\"/>" ) );
		}
		else
		{
			var cut = shown < length ? Invariant( $" stroke-dasharray=\"{shown} {length + 1}\"" ) : dashed;
			drawn.Append( Invariant( $"<path d=\"{d}\" fill=\"none\" stroke=\"{c.Rgb}\" stroke-opacity=\"{c.Alpha}\" stroke-width=\"{line.LineWidth}\"{cut}/>" ) );
		}
		drawn.Append( "</svg>" );
		return (drawn.ToString(), new Vector4( left, top, right - left, bottom - top ));
	}

	/// <summary>
	/// A regular polygon or circle element as an SVG document over its rect, filled or stroked, cut to the share of its
	/// perimeter its progress draws from its start angle; the document is <paramref name="bleed"/> bigger on every side, for
	/// a line wider than the room round it.
	/// </summary>
	public static string PolygonSvg( UiShapeElement shape, Vector2 size, Color color, float? progress = null, float? lineWidth = null, Vector2 bleed = default )
	{
		float w = MathF.Max( size.x, 1e-3f ), h = MathF.Max( size.y, 1e-3f );
		// No width draws a hairline, a pixel wide.
		float stroke = shape.PolygonFilled ? 0 : MathF.Max( lineWidth ?? shape.LineWidth, 1f );
		float rx = shape.Radius > 0 ? shape.Radius : MathF.Max( w * 0.5f - stroke * 0.5f, 0.5f );
		float ry = shape.Radius > 0 ? shape.Radius : MathF.Max( h * 0.5f - stroke * 0.5f, 0.5f );
		float cx = w * 0.5f, cy = h * 0.5f;
		float shown = Math.Clamp( progress ?? shape.Progress, 0, 1 );
		var c = Css( color );

		var svg = new StringBuilder();
		svg.Append( Invariant( $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"{-bleed.x} {-bleed.y} {w + bleed.x * 2} {h + bleed.y * 2}\">" ) );

		// A circle, or a polygon whose corner roundness rounds its edges all the way into one.
		bool round = shape.IsCircle || shape.Sides < 3 || shape.CornerRadius >= MathF.Min( rx, ry ) * 0.85f;
		if ( round )
		{
			// A polygon rounded all the way is the circle through its edges' middles, not its corners, its line centred there.
			float r = shape.IsCircle || shape.Sides < 3 ? MathF.Min( rx, ry )
				: MathF.Max( (MathF.Min( w, h ) * 0.5f) * MathF.Cos( MathF.PI / shape.Sides ), 0.5f );
			float circum = MathF.Tau * r;
			if ( shape.PolygonFilled )
			{
				svg.Append( Invariant( $"<circle cx=\"{cx}\" cy=\"{cy}\" r=\"{r}\" fill=\"{c.Rgb}\" fill-opacity=\"{c.Alpha}\"/>" ) );
			}
			else if ( shown > 0 )
			{
				float start = -shape.ProgressStartAngle;
				var dash = shown < 0.999f ? Invariant( $" stroke-dasharray=\"{shown * circum} {circum + 1}\"" ) : "";
				// Reversed, it runs anticlockwise from the same start: mirrored across the start's direction.
				var xform = shape.ProgressReverse ? Invariant( $" transform=\"translate({cx} {cy}) rotate({start}) scale(1 -1) translate({-cx} {-cy})\"" )
					: start != 0 ? Invariant( $" transform=\"rotate({start} {cx} {cy})\"" ) : "";
				svg.Append( Invariant( $"<circle cx=\"{cx}\" cy=\"{cy}\" r=\"{r}\" fill=\"none\" stroke=\"{c.Rgb}\" stroke-opacity=\"{c.Alpha}\" stroke-width=\"{stroke}\"{dash}{xform}/>" ) );
			}
			svg.Append( "</svg>" );
			return svg.ToString();
		}

		int sides = Math.Max( 3, shape.Sides );
		float angleOffset = shape.PolygonRotated ? MathF.PI / sides : 0;
		var corners = Regular( new Vector2( cx, cy ), new Vector2( rx, ry ), sides, angleOffset ).ToList();
		float perimeter = 0;
		for ( int i = 0; i < sides; i++ ) perimeter += (corners[(i + 1) % sides] - corners[i]).Length;
		var d = RoundedData( corners, shape.CornerRadius );
		if ( shape.PolygonFilled )
		{
			svg.Append( Invariant( $"<path d=\"{d}\" fill=\"{c.Rgb}\" fill-opacity=\"{c.Alpha}\"/>" ) );
		}
		else if ( shown > 0 )
		{
			var dash = shown < 0.999f ? Invariant( $" stroke-dasharray=\"{shown * perimeter} {perimeter + 1}\"" ) : "";
			svg.Append( Invariant( $"<path d=\"{d}\" fill=\"none\" stroke=\"{c.Rgb}\" stroke-opacity=\"{c.Alpha}\" stroke-width=\"{stroke}\"{dash}/>" ) );
		}
		svg.Append( "</svg>" );
		return svg.ToString();
	}

	// A regular polygon's corners, clockwise from the top, turned by an angle.
	static IEnumerable<Vector2> Regular( Vector2 middle, Vector2 radius, int sides, float turn )
	{
		for ( int i = 0; i < sides; i++ )
		{
			float a = turn + i * MathF.Tau / sides - MathF.PI * 0.5f;
			yield return middle + new Vector2( MathF.Cos( a ) * radius.x, MathF.Sin( a ) * radius.y );
		}
	}

	/// <summary>A polygon element's corners over its rect, rounded ones drawn in halfway to their curve.</summary>
	public static List<Vector2> PolygonCorners( UiShapeElement shape, Vector2 size )
	{
		int sides = Math.Max( 3, shape.Sides );
		var radius = shape.Radius > 0 ? new Vector2( shape.Radius ) : size * 0.5f;
		float sine = MathF.Sin( MathF.PI / sides );
		radius -= MathF.Min( shape.CornerRadius, MathF.Min( radius.x, radius.y ) * sine ) * sine * 0.25f;
		return Regular( size * 0.5f, radius, sides, shape.PolygonRotated ? MathF.PI / sides : 0 ).ToList();
	}

	/// <summary>
	/// The outline of a vector shape's first filled path over an area it's stretched or grown to, in at most so many
	/// corners: a corner cut across by a short edge becomes one, in the middle of that edge. Null where it takes more.
	/// </summary>
	public static List<Vector2> Outline( UiVectorShape shape, Vector2 size, bool expands, int most )
	{
		if ( shape.Paths.FirstOrDefault( p => p.DrawStyle == 2 && p.Corners.Count > 2 ) is not { } path ) return null;
		var r = shape.LayoutRect;
		var from = new Vector2( MathF.Max( r.z, 1e-3f ), MathF.Max( r.w, 1e-3f ) );
		var points = path.Corners.Select( c => expands ? c.Position - new Vector2( r.x, r.y ) + c.Expansion * (size - from)
			: (c.Position - new Vector2( r.x, r.y )) * (size / from) ).ToList();
		while ( points.Count > most && points.Count > 3 )
		{
			int n = points.Count;
			int cut = Enumerable.Range( 0, n ).MinBy( i => (points[(i + 1) % n] - points[i]).Length );
			points[cut] = (points[cut] + points[(cut + 1) % n]) * 0.5f;
			points.RemoveAt( (cut + 1) % n );
		}
		return points;
	}

	// Corners joined by lines, or by arcs of their radius, scaled as the corners are.
	static string PathData( IReadOnlyList<UiPathCorner> corners, bool closed, Func<UiPathCorner, Vector2> map, Vector2 scale )
	{
		var first = map( corners[0] );
		var d = new StringBuilder( Invariant( $"M{first.x} {first.y}" ) );
		for ( int i = 1; i < corners.Count + (closed ? 1 : 0); i++ )
		{
			var c = corners[i % corners.Count];
			var to = map( c );
			float radius = MathF.Abs( c.Radius );
			d.Append( radius > 0 ? Invariant( $" A{radius * scale.x} {radius * scale.y} 0 0 {(c.Radius < 0 ? 1 : 0)} {to.x} {to.y}" ) : Invariant( $" L{to.x} {to.y}" ) );
		}
		if ( closed ) d.Append( " Z" );
		return d.ToString();
	}

	// A closed path of corners joined by lines, each cut back along both its edges by a radius, as far as half of them, and
	// curved through the corner.
	static string RoundedData( IReadOnlyList<Vector2> corners, float radius )
	{
		var d = new StringBuilder();
		int n = corners.Count;
		for ( int i = 0; i < n; i++ )
		{
			var pos = corners[i];
			var command = i == 0 ? "M" : "L";
			if ( radius <= 0 ) { d.Append( Invariant( $"{command}{pos.x} {pos.y} " ) ); continue; }
			Vector2 toPrev = corners[(i - 1 + n) % n] - pos, toNext = corners[(i + 1) % n] - pos;
			float back = MathF.Min( radius, MathF.Min( toPrev.Length, toNext.Length ) * 0.5f );
			Vector2 a = pos + toPrev.Normal * back, b = pos + toNext.Normal * back;
			d.Append( Invariant( $"{command}{a.x} {a.y} Q{pos.x} {pos.y} {b.x} {b.y} " ) );
		}
		return d.Append( 'Z' ).ToString();
	}

	static (string Rgb, float Alpha) Css( Color c ) =>
		(Invariant( $"rgb({(int)MathF.Round( Math.Clamp( c.r, 0, 1 ) * 255 )},{(int)MathF.Round( Math.Clamp( c.g, 0, 1 ) * 255 )},{(int)MathF.Round( Math.Clamp( c.b, 0, 1 ) * 255 )})" ), Math.Clamp( c.a, 0, 1 ));

	static string Invariant( FormattableString s ) => s.ToString( CultureInfo.InvariantCulture );

	internal static float Number( object value, float fallback = 0 ) =>
		value is float or double or int or uint or long or short or ushort or byte or sbyte ? Convert.ToSingle( value ) : fallback;
}
