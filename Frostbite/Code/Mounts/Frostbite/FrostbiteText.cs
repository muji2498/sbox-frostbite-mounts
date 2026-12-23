using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Frostbite.Ui;
using Sandbox.UI;

namespace FrostbiteMounts;

/// <summary>
/// A text field drawn in a game font's own glyph outlines, at the screen's resolution, with the style's glow or shadow.
/// Laid out as a Scaleform text field: a two pixel gutter, then the line aligned within it. Without a font it draws a label.
/// </summary>
public sealed class FrostbiteText : Panel
{
	const float Gutter = 2;
	const int CacheLimit = 512;
	static readonly Dictionary<string, (Texture Texture, Vector2 Size, Rect Ink)> Cache = new();

	public UiFont Font { get; init; }
	/// <summary>Fonts drawing the characters <see cref="Font"/> has no outline for.</summary>
	public IReadOnlyList<UiFont> Fallbacks { get; init; } = Array.Empty<UiFont>();
	public float Size { get; init; } = 16;
	public Color Color { get; set; } = Color.White;
	public float LetterSpacing { get; init; }
	/// <summary>0 left, 1 right, 2 centre.</summary>
	public int HorizontalAlignment { get; init; }
	/// <summary>0 top, 1 bottom, 2 centre.</summary>
	public int VerticalAlignment { get; init; }
	public UiTextGlow Glow { get; init; }
	public UiTextShadow Shadow { get; init; }
	/// <summary>The field's size in design pixels.</summary>
	public Vector2 Field { get; init; }
	/// <summary>Centres the glyphs' own shapes in the field, rather than the line's advance and the font's height: a lone capital sits in the middle.</summary>
	public bool CentreInk { get; init; }
	/// <summary>The font family drawn when there's no font.</summary>
	public string FallbackFamily { get; init; } = "Roboto";

	public string Text { get; set; } = "";

	Panel _image;
	Label _label;
	string _drawn;

	public FrostbiteText()
	{
		Style.Position = PositionMode.Absolute;
		Style.Left = 0;
		Style.Top = 0;
		Style.Width = Length.Percent( 100 );
		Style.Height = Length.Percent( 100 );
		Style.PointerEvents = PointerEvents.None;
	}

	public override void Tick()
	{
		base.Tick();
		if ( Font is null ) { DrawLabel(); return; }

		float scale = ScaleToScreen;
		if ( scale <= 0 ) return;
		var text = Text ?? "";
		var key = string.Create( CultureInfo.InvariantCulture, $"{Font.Name}|{Size}|{MathF.Round( Size * scale )}|{Color}|{LetterSpacing}|{Glow}|{Shadow}|{text}" );
		if ( key == _drawn ) return;
		_drawn = key;

		if ( _image is null )
		{
			_image = new Panel();
			AddChild( _image );
			_image.Style.Position = PositionMode.Absolute;
			_image.Style.PointerEvents = PointerEvents.None;
			_image.Style.BackgroundRepeat = BackgroundRepeat.NoRepeat;
		}
		if ( text.Length == 0 ) { _image.Style.Display = DisplayMode.None; return; }

		if ( !Cache.TryGetValue( key, out var drawn ) )
		{
			if ( Cache.Count >= CacheLimit ) Cache.Clear();
			Cache[key] = drawn = Render( text, scale );
		}
		if ( drawn.Texture is null ) { _image.Style.Display = DisplayMode.None; return; }

		// The drawing's padding leaves room for the glow; the line itself sits at the field's alignment.
		float pad = Padding();
		var line = new Vector2( drawn.Size.x - pad * 2, drawn.Size.y - pad * 2 );
		// Centring the shapes is centring the line, moved by how far the shapes sit off the line's middle.
		var ink = CentreInk && drawn.Ink.Width > 0 ? drawn.Ink.Center - line * 0.5f : Vector2.Zero;
		float x = -ink.x + HorizontalAlignment switch
		{
			1 => Field.x - Gutter - line.x,
			2 => (Field.x - line.x) * 0.5f,
			_ => Gutter,
		};
		float y = -ink.y + VerticalAlignment switch
		{
			1 => Field.y - Gutter - line.y,
			2 => (Field.y - line.y) * 0.5f,
			_ => Gutter,
		};
		_image.Style.Display = DisplayMode.Flex;
		_image.Style.Left = Length.Pixels( x - pad );
		_image.Style.Top = Length.Pixels( y - pad );
		_image.Style.Width = Length.Pixels( drawn.Size.x );
		_image.Style.Height = Length.Pixels( drawn.Size.y );
		_image.Style.BackgroundImage = drawn.Texture;
		_image.Style.BackgroundSizeX = Length.Pixels( drawn.Size.x );
		_image.Style.BackgroundSizeY = Length.Pixels( drawn.Size.y );
	}

	/// <summary>How wide a line of text is drawn, in design pixels, without the field's gutter.</summary>
	public float LineWidth( string text )
	{
		if ( string.IsNullOrEmpty( text ) ) return 0;
		if ( Font is null ) return text.Length * Size * 0.6f;
		float unit = Size / Font.Units;
		Outline( text, unit, out float width, out _ );
		return width * unit;
	}

	float Padding() => MathF.Ceiling( MathF.Max( Glow is null ? 0 : MathF.Max( Glow.Blur.x, Glow.Blur.y ),
		Shadow is null ? 0 : MathF.Max( Shadow.Blur.x, Shadow.Blur.y ) + Shadow.Distance ) ) + 1;

	// The line in design pixels, drawn at the screen's scale: the glow or shadow blurred beneath the glyphs.
	(Texture, Vector2, Rect) Render( string text, float scale )
	{
		float unit = Size / Font.Units;
		float pad = Padding();
		var path = Outline( text, unit, out float width, out var bounds );
		// The shapes' bounds from the line's top left, in design pixels.
		var ink = bounds.Width > 0 ? new Rect( bounds.Left * unit, (bounds.Top + Font.Ascent) * unit, bounds.Width * unit, bounds.Height * unit ) : default;
		var size = new Vector2( width * unit + pad * 2, (Font.Ascent + Font.Descent) * unit + pad * 2 );
		int w = Math.Max( 1, (int)MathF.Ceiling( size.x * scale ) ), h = Math.Max( 1, (int)MathF.Ceiling( size.y * scale ) );
		var view = new Vector4( -pad / unit, -Font.Ascent - pad / unit, size.x / unit, size.y / unit );

		var image = new Bitmap( w, h, false );
		if ( Shadow is { } shadow )
		{
			var offset = new Vector2( MathF.Cos( shadow.Angle * MathF.PI / 180 ), MathF.Sin( shadow.Angle * MathF.PI / 180 ) ) * shadow.Distance;
			var under = Svg( path, view - new Vector4( offset.x / unit, offset.y / unit, 0, 0 ), shadow.Color, w, h );
			if ( under is not null ) { Blur( under, shadow.Blur, scale ); image.DrawBitmap( under, new Rect( 0, 0, w, h ) ); }
		}
		if ( Glow is { } glow && Svg( path, view, glow.Color, w, h ) is { } halo )
		{
			Blur( halo, glow.Blur, scale );
			// Strength is a percentage: each whole hundred is one more pass of the halo.
			for ( int i = 0; i < Math.Clamp( (int)MathF.Round( glow.Strength / 100 ), 1, 3 ); i++ ) image.DrawBitmap( halo, new Rect( 0, 0, w, h ) );
		}
		if ( Svg( path, view, Color, w, h ) is { } glyphs ) image.DrawBitmap( glyphs, new Rect( 0, 0, w, h ) );
		return (image.ToTexture( false ), size, ink);
	}

	static void Blur( Bitmap bitmap, Vector2 blur, float scale )
	{
		float radius = MathF.Max( blur.x, blur.y ) * scale * 0.5f;
		if ( radius > 0.25f ) bitmap.Blur( radius, true );
	}

	// The line's outlines as SVG path data in font units, the pen starting at the origin on the baseline.
	// Bounds are the outline's points' (a curve's control points included), y down from the baseline.
	string Outline( string text, float unit, out float width, out Rect bounds )
	{
		var min = new Vector2( float.MaxValue ); var max = new Vector2( float.MinValue );
		void Grow( Vector2 p ) { min = new Vector2( MathF.Min( min.x, p.x ), MathF.Min( min.y, p.y ) ); max = new Vector2( MathF.Max( max.x, p.x ), MathF.Max( max.y, p.y ) ); }
		var d = new StringBuilder();
		float pen = 0, spacing = LetterSpacing / unit;
		char previous = '\0';
		foreach ( var c in text )
		{
			if ( Glyph( c ) is not var (glyph, font) ) continue;
			// A fallback font's glyphs are scaled to this font's em, on the same baseline.
			float k = Font.Units / font.Units;
			if ( previous != '\0' ) pen += spacing + Font.Kerning.GetValueOrDefault( (previous, c) );
			foreach ( var s in glyph.Outline )
			{
				var to = s.To * k + new Vector2( pen, 0 );
				Grow( to );
				switch ( s.Kind )
				{
					case UiPathKind.Move: d.Append( string.Create( CultureInfo.InvariantCulture, $"M{to.x} {to.y}" ) ); break;
					case UiPathKind.Line: d.Append( string.Create( CultureInfo.InvariantCulture, $"L{to.x} {to.y}" ) ); break;
					default:
						var control = s.Control * k + new Vector2( pen, 0 );
					Grow( control );
						d.Append( string.Create( CultureInfo.InvariantCulture, $"Q{control.x} {control.y} {to.x} {to.y}" ) );
						break;
				}
			}
			pen += glyph.Advance * k;
			previous = c;
		}
		width = pen;
		bounds = min.x <= max.x ? new Rect( min, max - min ) : default;
		return d.ToString();
	}

	// A character's glyph: this font's, or the first fallback's where this font has no outline for it (its library left it out).
	(UiGlyph, UiFont)? Glyph( char c )
	{
		if ( Font.Glyphs.TryGetValue( c, out var own ) && (own.Outline.Count > 0 || char.IsWhiteSpace( c )) ) return (own, Font);
		foreach ( var font in Fallbacks )
			if ( font is not null && font.Glyphs.TryGetValue( c, out var other ) && other.Outline.Count > 0 ) return (other, font);
		return own is null ? null : (own, Font);
	}

	static Bitmap Svg( string path, Vector4 view, Color color, int w, int h )
	{
		if ( path.Length == 0 ) return null;
		var svg = string.Create( CultureInfo.InvariantCulture,
			$"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{w}\" height=\"{h}\" viewBox=\"{view.x} {view.y} {view.z} {view.w}\">" +
			$"<path fill=\"rgb({(int)(color.r * 255)},{(int)(color.g * 255)},{(int)(color.b * 255)})\" fill-opacity=\"{color.a}\" fill-rule=\"evenodd\" d=\"{path}\"/></svg>" );
		return Bitmap.CreateFromSvgString( svg, w, h );
	}

	void DrawLabel()
	{
		if ( _label is null )
		{
			_label = new Label();
			AddChild( _label );
			Style.Set( "display", "flex" );
			Style.Set( "justify-content", HorizontalAlignment switch { 1 => "flex-end", 2 => "center", _ => "flex-start" } );
			Style.Set( "align-items", VerticalAlignment switch { 1 => "flex-end", 2 => "center", _ => "flex-start" } );
			_label.Style.FontFamily = FallbackFamily;
			_label.Style.FontSize = Length.Pixels( Size );
			_label.Style.FontColor = Color;
			_label.Style.WhiteSpace = WhiteSpace.NoWrap;
			_label.Style.PointerEvents = PointerEvents.None;
			if ( LetterSpacing != 0 ) _label.Style.LetterSpacing = Length.Pixels( LetterSpacing );
		}
		_label.Text = Text ?? "";
	}
}
