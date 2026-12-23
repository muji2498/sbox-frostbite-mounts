using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Frostbite.Resources;
using Frostbite.Ui;
using Sandbox.UI;

namespace FrostbiteMounts;

/// <summary>
/// Builds panels from a game's UI widgets, in the widgets' design pixels: each element placed as the game lays it out,
/// text in its font style, bitmaps cut from their texture atlases, fills and frames, nested widgets and their tilt.
/// </summary>
public sealed class FrostbiteUiBuilder
{
	readonly UiLibrary _ui;
	readonly FrostbiteGameMount _mount;
	readonly Dictionary<string, Texture> _textures = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The font family text is drawn in where the game's font can't be read.</summary>
	public string FontFamily { get; init; } = "Roboto";

	/// <summary>Layers left out, with which of its widget's layers of the same name each is, counting from 1.</summary>
	public Func<UiLayer, int, bool> ShowLayer { get; init; } = ( _, _ ) => true;

	/// <summary>Elements left out, with what they hold.</summary>
	public Func<UiElement, bool> ShowElement { get; init; } = _ => true;

	/// <summary>
	/// Each element's size, given the size it's laid out at: where something the game sizes as it runs (a bar as long as
	/// the most health there is, say) takes the place of the size it was designed at. Elements positioned against their
	/// parent's edges follow a parent this resizes.
	/// </summary>
	public Func<UiElement, Vector2, Vector2> Resize { get; init; } = ( _, size ) => size;

	/// <summary>
	/// How many times a shape repeated round its centre is drawn, spread evenly from its first: one a charge, say. Null
	/// keeps the element's own copies and angles.
	/// </summary>
	public Func<UiElement, int?> Repeat { get; init; } = _ => null;

	/// <summary>Elements shown whole though they're laid out hidden or clear, as the game brings them in.</summary>
	public Func<UiElement, bool> Reveal { get; init; } = _ => false;

	/// <summary>The SVG image an image element shows in place of its own, by asset name: one the game sets as it runs. Null keeps its own.</summary>
	public Func<UiElement, string> ImageOf { get; init; } = _ => null;

	/// <summary>How far an element is moved from where it's laid out: where the game stacks elements as they come and go.</summary>
	public Func<UiElement, Vector2> Move { get; init; } = _ => Vector2.Zero;

	/// <summary>The width a line, or a polygon's line, is drawn at; null keeps its own.</summary>
	public Func<UiElement, float?> LineWidth { get; init; } = _ => null;

	/// <summary>Text elements whose glyphs' own shapes are centred in them, rather than their line.</summary>
	public Func<UiElement, bool> CentreInk { get; init; } = _ => false;

	/// <summary>How many dashes a dashed line is as long as; null keeps its own.</summary>
	public Func<UiElement, float?> Dashes { get; init; } = _ => null;

	/// <summary>Screen pixels to a design pixel, which shapes are drawn at; 0 draws them at a few times their design size.</summary>
	public float PixelScale { get; init; }

	/// <summary>Distance from the eye to the screen, in design pixels; 0 draws tilts flat.</summary>
	public float Perspective { get; init; }

	// The instance names of the elements being built, outermost first.
	readonly List<string> _within = new();

	/// <summary>
	/// The names the element being built goes by: its instance name, and that after each named element it's within
	/// ("LeftAbility/Icon"), which tells apart the elements of a widget placed more than once.
	/// </summary>
	public IEnumerable<string> Names( UiElement e )
	{
		if ( string.IsNullOrEmpty( e.InstanceName ) ) yield break;
		yield return e.InstanceName;
		for ( int i = _within.Count - 1; i >= 0; i-- ) yield return $"{_within[i]}/{e.InstanceName}";
	}

	// The colours the widget being built is given, by the field of its interface.
	Dictionary<int, Color> _colors = new();

	// What the widget being built gives one it places, of its own colours or of those it's given.
	Dictionary<int, Color> Given( UiElement placed )
	{
		var given = new Dictionary<int, Color>();
		foreach ( var (field, feed) in placed.GivenColors ?? new Dictionary<int, UiColorFeed>() )
			if ( feed.Color is { } color || _colors.TryGetValue( feed.Field, out color ) ) given[field] = color;
		return given;
	}

	void Register<T>( Dictionary<string, T> into, UiElement e, T value )
	{
		foreach ( var name in Names( e ) ) into.TryAdd( name, value );
	}

	/// <summary>Built elements by any of their <see cref="Names"/>; the first built of a name wins.</summary>
	public Dictionary<string, Panel> Named { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Built text fields by name; the first built of a name wins.</summary>
	public Dictionary<string, FrostbiteText> Texts { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Lines, polygons and filled rectangles by name, each drawn to the share of its length it's given; the first built of a name wins.</summary>
	public Dictionary<string, Action<float>> Meters { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>What recolours a text, polygon or repeated shape, by name, and the colour it's built in; the first built of a name wins.</summary>
	public Dictionary<string, (Color Color, Action<Color> Set)> Tints { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>What sets the width of a polygon's line, or the size of a repeated shape's copies, by name, in design pixels; the first built of a name wins.</summary>
	public Dictionary<string, Action<float>> Thickness { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Backdrop areas by the instance name of the dummy that shapes them; the first built of a name wins.</summary>
	public Dictionary<string, Panel> Backdrops { get; } = new( StringComparer.OrdinalIgnoreCase );

	// Scrolling bands: the panel, its period and its speed in design pixels.
	readonly List<(Panel Panel, float Period, float Speed)> _bands = new();

	public FrostbiteUiBuilder( UiLibrary ui, FrostbiteGameMount mount )
	{
		_ui = ui;
		_mount = mount;
	}

	// The backdrop being drawn, the panel it's drawn in, and that panel's place in the root.
	(UiBackdrop Backdrop, Panel Layer, Vector2 Origin)? _backdrop;

	/// <summary>A widget's panel at its own size, its top left at the given point of its parent.</summary>
	public Panel Build( Panel parent, UiWidget widget, Vector2 at ) => Build( parent, widget, new Rect( at, widget.Size ), at, 0 );

	/// <summary>A widget's panel over a rect of its parent, its elements laid out against the rect as they follow their parent's size.</summary>
	public Panel Build( Panel parent, UiWidget widget, Rect rect ) => Build( parent, widget, rect, rect.Position, 0 );

	// Origin is the widget's top left in the root. Its elements are laid out at the rect's size, against the size the
	// widget was designed at.
	Panel Build( Panel parent, UiWidget widget, Rect rect, Vector2 origin, int depth )
	{
		var root = Box( parent, rect );
		root.AddClass( "fb-widget" );
		var size = rect.Size;

		var outer = _backdrop;
		// A backdrop sits beneath everything of its widget, so it has a layer of its own below them.
		if ( widget.Backdrop is { } backdrop ) _backdrop = (backdrop, Box( root, new Rect( 0, size ) ), origin);

		var seen = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		foreach ( var layer in widget.Layers )
		{
			int occurrence = seen[layer.Name ?? ""] = seen.GetValueOrDefault( layer.Name ?? "" ) + 1;
			if ( !ShowLayer( layer, occurrence ) ) continue;
			var panel = Box( root, new Rect( 0, size ) );
			if ( !layer.Visible ) panel.Style.Display = DisplayMode.None;
			foreach ( var element in layer.Elements ) Add( panel, element, size, widget.Size, origin, depth );
		}

		_backdrop = outer;
		return root;
	}

	// Origin is the parent's top left in the root; the parent is laid out at one size, designed at another.
	void Add( Panel parent, UiElement e, Vector2 parentSize, Vector2 designSize, Vector2 origin, int depth )
	{
		if ( !ShowElement( e ) ) return;
		if ( e.ColorField != 0 && _colors.TryGetValue( e.ColorField, out var color ) ) e = e with { Color = color.WithAlpha( e.Color.a ) };
		var image = e.Kind == UiElementKind.Image ? ImageOf( e ) : null;
		if ( image is not null || Reveal( e ) )
			e = e with { Visible = true, Image = image ?? e.Image, Color = e.Color.a > 0 ? e.Color : e.Color.WithAlpha( 1 ) };

		var inner = e.Kind == UiElementKind.Widget && e.WidgetName is not null && depth < 16 ? _ui.Widget( e.WidgetName ) : null;
		// A placed widget keeps its own size unless the reference sizes it.
		var size = inner is not null && e.Source?.Get( "UseElementSize", false ) != true ? inner.Size : e.Size;
		var rect = Place( e, parentSize, designSize, size );
		var resized = Resize( e, rect.Size );
		if ( resized != rect.Size )
		{
			// Grown about its anchor, so one held to the right edge stays there.
			var anchor = e.LayoutMode == 1 ? Vector2.Zero : e.Anchor;
			rect = new Rect( rect.Position - (resized - rect.Size) * anchor, resized );
		}
		rect.Position += Move( e );
		var at = origin + rect.Position;

		void Within( Action build )
		{
			bool named = !string.IsNullOrEmpty( e.InstanceName );
			if ( named ) _within.Add( e.InstanceName );
			build();
			if ( named ) _within.RemoveAt( _within.Count - 1 );
		}

		Panel panel = null;
		if ( inner is not null )
		{
			var outer = _colors;
			_colors = Given( e );
			Within( () => panel = Build( parent, inner, rect, at, depth + 1 ) );
			_colors = outer;
		}
		else panel = Box( parent, rect );
		Register( Named, e, panel );
		if ( !e.Visible ) panel.Style.Display = DisplayMode.None;
		if ( e.Kind is UiElementKind.Container or UiElementKind.Widget && e.Color.a < 0.999f )
			panel.Style.Opacity = e.Color.a;

		var transform = Transform( e );
		switch ( e.Kind )
		{
			case UiElementKind.Text: Text( panel, e, rect.Size ); break;
			case UiElementKind.Bitmap: Bitmap( panel, e, rect.Size ); break;
			case UiElementKind.Fill: Fill( panel, e ); break;
			case UiElementKind.Dummy: Backdrop( e, at, rect.Size ); break;
			case UiElementKind.Image: Image( panel, e, rect.Size ); break;
			case UiElementKind.Shape when _mount.Database?.Conventions.VectorUiShapes == true: Shape( panel, e, rect.Size ); break;
		}
		if ( transform.Length > 0 ) panel.Style.Set( "transform", transform );

		if ( e.Children.Count > 0 ) Within( () =>
		{
			foreach ( var child in e.Children ) Add( panel, child, rect.Size, e.Size, at, depth );
		} );
	}

	// A dummy that asks for it shapes the backdrop: the backdrop's colour over the dummy's area, grown by its expansion.
	void Backdrop( UiElement e, Vector2 at, Vector2 size )
	{
		if ( !e.DrawsBackdrop || _backdrop is not var (backdrop, layer, origin) ) return;
		var area = size + backdrop.Expand * 2;
		var fill = Box( layer, new Rect( at - origin - backdrop.Expand, area ) );
		fill.Style.BackgroundColor = Multiply( backdrop.Color, e.Color );
		fill.Style.Overflow = OverflowMode.Hidden;
		if ( !string.IsNullOrEmpty( e.InstanceName ) ) Backdrops.TryAdd( e.InstanceName, fill );
		Lines( fill, backdrop.Scanlines, area.y );
		Lines( fill, backdrop.Bands, area.y );
	}

	// Lines spaced to fit the area's height so many times, drawn twice its height tall from its bottom up so it can grow
	// upward and still be covered; one more period tall when it scrolls.
	void Lines( Panel fill, UiScanlines lines, float height )
	{
		if ( lines is null || height <= 0 ) return;
		float period = height / lines.Count;
		float tall = height * 2 + (lines.Speed != 0 ? period : 0);
		var panel = new Panel();
		fill.AddChild( panel );
		panel.Style.Position = PositionMode.Absolute;
		panel.Style.Left = Length.Pixels( 0 );
		panel.Style.Bottom = Length.Pixels( 0 );
		panel.Style.Width = Length.Percent( 100 );
		panel.Style.Height = Length.Pixels( tall );
		panel.Style.PointerEvents = PointerEvents.None;
		panel.Style.BackgroundImage = LineTexture( period, tall, lines.Alpha );
		panel.Style.BackgroundSizeX = Length.Percent( 100 );
		panel.Style.BackgroundSizeY = Length.Percent( 100 );
		panel.Style.BackgroundRepeat = BackgroundRepeat.NoRepeat;
		if ( lines.Speed != 0 ) _bands.Add( (panel, period, lines.Speed * height) );
	}

	// A column of soft light lines, two texels to a design pixel.
	Texture LineTexture( float period, float tall, float alpha )
	{
		var key = string.Create( CultureInfo.InvariantCulture, $"lines|{period:0.###}|{tall:0.#}|{alpha:0.###}" );
		if ( _textures.TryGetValue( key, out var cached ) ) return cached;
		int rows = Math.Clamp( (int)MathF.Ceiling( tall * 2 ), 1, 4096 );
		var bytes = new byte[rows * 4];
		for ( int y = 0; y < rows; y++ )
		{
			float wave = 0.5f + 0.5f * MathF.Cos( (y + 0.5f) / 2 / period * MathF.Tau );
			bytes[y * 4] = bytes[y * 4 + 1] = bytes[y * 4 + 2] = 255;
			bytes[y * 4 + 3] = (byte)Math.Clamp( alpha * wave * 255 + 0.5f, 0, 255 );
		}
		return _textures[key] = Texture.Create( 1, rows ).WithName( key ).WithData( bytes ).Finish();
	}

	/// <summary>Scrolls the backdrops' moving bands to where they are at a time, in seconds.</summary>
	public void Animate( float time )
	{
		foreach ( var (panel, period, speed) in _bands )
			if ( panel.IsValid() ) panel.Style.Bottom = Length.Pixels( -((time * speed % period + period) % period) );
	}

	// Laid out by an anchor that places the element's own matching point at the same fraction of its parent, or by its
	// position at the parent's design size: an axis that stretches keeps its margins to both edges, one that doesn't moves
	// by its share of how much the parent has grown.
	static Rect Place( UiElement e, Vector2 parentSize, Vector2 designSize, Vector2 size )
	{
		if ( e.LayoutMode != 1 ) return new Rect( e.Anchor * (parentSize - size) + e.Offset, size );
		if ( designSize.x <= 0 || designSize.y <= 0 ) designSize = parentSize;
		var growth = parentSize - designSize;
		(float At, float Size) Axis( float position, float length, float growth, bool stretches, float share ) =>
			stretches ? (position, MathF.Max( length + growth, 0 )) : (position + growth * share, length);
		var (x, w) = Axis( e.Position.x, size.x, growth.x, e.Expansion.z >= 0.5f, e.Expansion.x );
		var (y, h) = Axis( e.Position.y, size.y, growth.y, e.Expansion.w >= 0.5f, e.Expansion.y );
		return new Rect( x, y, w, h );
	}

	// A tilt about the element's middle, seen in perspective from in front of it.
	// The game's depth runs into the screen and the panels' out of it, so turns about x and y go the other way.
	string Transform( UiElement e )
	{
		if ( e.Rotation == default ) return "";
		var r = new Vector3( -e.Rotation.x, -e.Rotation.y, e.Rotation.z );
		var perspective = Perspective > 0 ? string.Create( CultureInfo.InvariantCulture, $"perspective({Perspective}px) " ) : "";
		return perspective + string.Create( CultureInfo.InvariantCulture, $"rotateX({r.x}deg) rotateY({r.y}deg) rotateZ({r.z}deg) " );
	}

	static Panel Box( Panel parent, Rect rect )
	{
		var panel = new Panel();
		parent.AddChild( panel );
		Place( panel, rect );
		return panel;
	}

	// Places a panel about the middle of an element, at least a size, and returns the size it's given: an even number of
	// screen pixels, so that every panel about the same middle is moved to whole pixels alike and they stay concentric.
	Vector2 Concentric( Panel panel, Vector2 element, Vector2 least )
	{
		float scale = PixelScale > 0 ? PixelScale : 1;
		var room = new Vector2( MathF.Ceiling( least.x * scale * 0.5f ), MathF.Ceiling( least.y * scale * 0.5f ) ) * 2 / scale;
		Place( panel, new Rect( (element - room) * 0.5f, room ) );
		return room;
	}

	static void Place( Panel panel, Rect rect )
	{
		panel.Style.Position = PositionMode.Absolute;
		panel.Style.Left = Length.Pixels( rect.Left );
		panel.Style.Top = Length.Pixels( rect.Top );
		panel.Style.Width = Length.Pixels( rect.Width );
		panel.Style.Height = Length.Pixels( rect.Height );
		panel.Style.PointerEvents = PointerEvents.None;
	}

	readonly Dictionary<string, List<UiFont>> _fallbacks = new();

	// The other fonts of the collection a font alias comes from.
	List<UiFont> Fallbacks( string alias )
	{
		alias ??= "";
		if ( !_fallbacks.TryGetValue( alias, out var fonts ) )
			_fallbacks[alias] = fonts = _ui.FontAliasesBeside( alias ).Select( _ui.Font ).Where( f => f is not null ).Distinct().ToList();
		return fonts;
	}

	void Text( Panel panel, UiElement e, Vector2 size )
	{
		var font = e.FontStyle;
		var text = new FrostbiteText
		{
			Font = _ui.Font( font?.Font ),
			Size = font?.Size is > 0 ? font.Size : 16,
			Color = Multiply( font?.Color ?? Color.White, e.Color ),
			LetterSpacing = font?.LetterSpacing ?? 0,
			HorizontalAlignment = e.Text?.HorizontalAlignment ?? 0,
			VerticalAlignment = e.Text?.VerticalAlignment ?? 0,
			Fallbacks = Fallbacks( font?.Font ),
			// The element's opacity fades its glow and shadow with it.
			Glow = font?.Glow is { } glow ? glow with { Color = glow.Color.WithAlphaMultiplied( e.Color.a ) } : null,
			Shadow = font?.Shadow is { } shadow ? shadow with { Color = shadow.Color.WithAlphaMultiplied( e.Color.a ) } : null,
			Field = size,
			CentreInk = CentreInk( e ),
			FallbackFamily = FontFamily,
			Text = InitialText( e ),
		};
		panel.AddChild( text );
		Register( Texts, e, text );
		Register( Tints, e, (text.Color, c => text.Color = c) );
	}

	/// <summary>A text in a font the game names by alias, laid out in a field of a size.</summary>
	public FrostbiteText MakeText( string font, float size, Color color, Vector2 field, int horizontal = 2, int vertical = 2 ) => new()
	{
		Font = _ui.Font( font ),
		Size = size,
		Color = color,
		HorizontalAlignment = horizontal,
		VerticalAlignment = vertical,
		Fallbacks = Fallbacks( font ),
		Field = field,
		FallbackFamily = FontFamily,
	};

	/// <summary>An icon from a movie's icon sheet, at a size, in its own panel clipped to it.</summary>
	public Panel Icon( Panel parent, UiIcon icon, Vector2 size, Color tint )
	{
		if ( icon is null || TextureOf( icon.Image ) is not { } texture || texture.Width <= 0 || texture.Height <= 0 ) return null;
		var full = new Vector2( texture.Width, texture.Height );
		var span = icon.Max - icon.Min;
		if ( span.x <= 0 || span.y <= 0 ) return null;
		var panel = Box( parent, new Rect( 0, size ) );
		panel.Style.Overflow = OverflowMode.Hidden;
		var atlas = new Panel();
		panel.AddChild( atlas );
		var scale = size / span;
		atlas.Style.Position = PositionMode.Absolute;
		atlas.Style.Left = Length.Pixels( -icon.Min.x * scale.x );
		atlas.Style.Top = Length.Pixels( -icon.Min.y * scale.y );
		atlas.Style.Width = Length.Pixels( full.x * scale.x );
		atlas.Style.Height = Length.Pixels( full.y * scale.y );
		atlas.Style.PointerEvents = PointerEvents.None;
		atlas.Style.BackgroundImage = texture;
		atlas.Style.BackgroundSizeX = Length.Percent( 100 );
		atlas.Style.BackgroundSizeY = Length.Percent( 100 );
		atlas.Style.BackgroundRepeat = BackgroundRepeat.NoRepeat;
		atlas.Style.BackgroundTint = tint;
		return panel;
	}

	// What a text shows before anything sets it: its localized id, or its own entries.
	string InitialText( UiElement e )
	{
		if ( e.Text is not { } text ) return "";
		if ( !string.IsNullOrEmpty( text.Sid ) ) return _mount.Text?[text.Sid] ?? text.Sid;
		if ( text.SidHash != 0 && _mount.Text?[text.SidHash] is { } named ) return named;
		var result = "";
		foreach ( var (value, localized) in text.Entries )
			result += localized ? _mount.Text?[value] ?? value : value;
		return result;
	}

	// The part of the atlas the texture id names, scaled so that part fills the element.
	void Bitmap( Panel panel, UiElement e, Vector2 size )
	{
		if ( Region( e ) is not { } region || TextureOf( region.Texture ) is not { } texture ) return;
		var uv = e.UvRect;
		var span = region.Max - region.Min;
		var from = region.Min + span * new Vector2( MathF.Min( uv.x, uv.z ), MathF.Min( uv.y, uv.w ) );
		var to = region.Min + span * new Vector2( MathF.Max( uv.x, uv.z ), MathF.Max( uv.y, uv.w ) );
		var shown = to - from;
		if ( shown.x <= 0 || shown.y <= 0 ) return;

		// Flipped UVs draw from a mirrored copy of the atlas, where the region is mirrored too.
		var flip = new Vector2( uv.x > uv.z ? -1 : 1, uv.y > uv.w ? -1 : 1 );
		if ( flip != Vector2.One )
		{
			if ( Mirrored( region.Texture, flip.x < 0, flip.y < 0 ) is not { } mirrored ) return;
			texture = mirrored;
			(from, to) = (new Vector2( flip.x < 0 ? 1 - to.x : from.x, flip.y < 0 ? 1 - to.y : from.y ),
				new Vector2( flip.x < 0 ? 1 - from.x : to.x, flip.y < 0 ? 1 - from.y : to.y ));
		}

		// The panel clips the whole atlas, placed so the region fills it.
		var full = size / shown;
		panel.Style.Overflow = OverflowMode.Hidden;
		var atlas = new Panel();
		panel.AddChild( atlas );
		atlas.AddClass( "fb-atlas" );
		atlas.Style.Position = PositionMode.Absolute;
		atlas.Style.Left = Length.Pixels( -from.x * full.x );
		atlas.Style.Top = Length.Pixels( -from.y * full.y );
		atlas.Style.Width = Length.Pixels( full.x );
		atlas.Style.Height = Length.Pixels( full.y );
		atlas.Style.PointerEvents = PointerEvents.None;
		atlas.Style.BackgroundImage = texture;
		atlas.Style.BackgroundSizeX = Length.Percent( 100 );
		atlas.Style.BackgroundSizeY = Length.Percent( 100 );
		atlas.Style.BackgroundRepeat = BackgroundRepeat.NoRepeat;
		atlas.Style.BackgroundTint = e.Color;
	}

	// The atlas mirrored, decoded from the game's data: panels mirrored by a transform aren't clipped where they're drawn.
	Texture Mirrored( string name, bool x, bool y )
	{
		var key = $"{name}|{(x ? "x" : "")}{(y ? "y" : "")}";
		if ( _textures.TryGetValue( key, out var cached ) ) return cached;
		Texture texture = null;
		try
		{
			if ( _mount.Database is { } db && db.Res.TryGetValue( name, out var res ) )
			{
				var header = db.ReadTexture( res );
				if ( TextureDecoder.Decode( header, db.GetChunkData( header.ChunkId ), int.MaxValue ) is var (w, h, rgba) )
				{
					var bytes = new byte[w * h * 4];
					for ( int py = 0; py < h; py++ )
						for ( int px = 0; px < w; px++ )
						{
							int from = ((y ? h - 1 - py : py) * w + (x ? w - 1 - px : px)) * 4, to = (py * w + px) * 4;
							for ( int c = 0; c < 4; c++ ) bytes[to + c] = (byte)Math.Clamp( rgba[from + c] * 255 + 0.5f, 0, 255 );
						}
					texture = Texture.Create( w, h ).WithName( key ).WithData( bytes ).Finish();
				}
			}
		}
		catch ( Exception e ) { Log.Warning( $"{name}: couldn't mirror: {e.Message}" ); }
		return _textures[key] = texture;
	}

	/// <summary>
	/// The whole of a shape whose texture id holds only its top left quarter, such as a ring, mirrored into the other three
	/// from the game's data in one texture, so no seams show where the quarters meet.
	/// </summary>
	public Texture Quartered( string textureId )
	{
		if ( _ui.Texture( textureId ) is not { } region ) return null;
		var key = $"{region.Texture}|{textureId}|quartered";
		if ( _textures.TryGetValue( key, out var cached ) ) return cached;
		Texture texture = null;
		try
		{
			if ( _mount.Database is { } db && db.Res.TryGetValue( region.Texture, out var res ) )
			{
				var header = db.ReadTexture( res );
				if ( TextureDecoder.Decode( header, db.GetChunkData( header.ChunkId ), int.MaxValue ) is var (w, h, rgba) )
				{
					int x0 = Math.Clamp( (int)MathF.Round( region.Min.x * w ), 0, w ), y0 = Math.Clamp( (int)MathF.Round( region.Min.y * h ), 0, h );
					int n = Math.Clamp( (int)MathF.Round( region.Max.x * w ), x0, w ) - x0, m = Math.Clamp( (int)MathF.Round( region.Max.y * h ), y0, h ) - y0;
					if ( n > 0 && m > 0 )
					{
						var bytes = new byte[n * 2 * m * 2 * 4];
						for ( int py = 0; py < m * 2; py++ )
							for ( int px = 0; px < n * 2; px++ )
							{
								int sx = px < n ? px : n * 2 - 1 - px, sy = py < m ? py : m * 2 - 1 - py;
								int from = ((y0 + sy) * w + x0 + sx) * 4, to = (py * n * 2 + px) * 4;
								for ( int c = 0; c < 4; c++ ) bytes[to + c] = (byte)Math.Clamp( rgba[from + c] * 255 + 0.5f, 0, 255 );
							}
						texture = Texture.Create( n * 2, m * 2 ).WithName( key ).WithData( bytes ).Finish();
					}
				}
			}
		}
		catch ( Exception e ) { Log.Warning( $"{textureId}: couldn't make whole: {e.Message}" ); }
		return _textures[key] = texture;
	}

	UiTextureRegion Region( UiElement e )
	{
		if ( _ui.Texture( e.TextureId ) is { } mapped ) return mapped;
		return e.Texture is not null ? new UiTextureRegion( e.TextureId, e.Texture, Vector2.Zero, Vector2.One ) : null;
	}

	public Texture TextureOf( string name )
	{
		if ( name is null ) return null;
		if ( !_textures.TryGetValue( name, out var texture ) ) _textures[name] = texture = _mount.LoadTexture( name );
		return texture;
	}

	/// <summary>Sets a bitmap panel to the part of its atlas a texture id names.</summary>
	public bool SetTexture( Panel panel, string textureId, Vector2 size, Color tint )
	{
		var element = new UiElement { TextureId = textureId, UvRect = new Vector4( 0, 0, 1, 1 ), Color = tint };
		Bitmap( panel, element, size );
		return panel.Descendants.Any( c => c.HasClass( "fb-atlas" ) );
	}

	/// <summary>The size of a texture id's part of its atlas, in texture pixels.</summary>
	public Vector2? RegionSize( string textureId )
	{
		if ( _ui.Texture( textureId ) is not { } region || TextureOf( region.Texture ) is not { } texture ) return null;
		return (region.Max - region.Min) * new Vector2( texture.Width, texture.Height );
	}

	// An SVG image over the element, in its colour.
	void Image( Panel panel, UiElement e, Vector2 size )
	{
		if ( _ui.SvgImage( e.Image ) is { } image ) Svg( panel, UiSvgImages.Svg( image, e.ImagePadding ), size, e.Color );
	}

	// Blurs and dims what's behind the panel, within an outline of up to MaxOutline corners or, with none, the panel's box.
	// The engine blurs and lightens what's behind; a blur alone reads as the same glass over a scene.
	static void Glass( Panel panel, float lightness, float alpha, List<Vector2> outline, Vector2 size )
	{
		panel.Style.Set( "backdrop-filter", string.Create( CultureInfo.InvariantCulture, $"blur(12px) brightness({MathF.Min( lightness, 1 ) * 0.8f})" ) );
		panel.Style.BackgroundColor = new Color( 0, 0, 0, 0.15f * alpha );
		if ( outline is null || size.x <= 0 || size.y <= 0 ) return;
		var points = outline.Select( p => string.Create( CultureInfo.InvariantCulture, $"{p.x / size.x * 100:0.###}% {p.y / size.y * 100:0.###}%" ) );
		panel.Style.Set( "border-shape", $"polygon({string.Join( ", ", points )})" );
	}

	// The most corners a panel's outline takes.
	const int MaxOutline = 8;

	// A vector shape asset drawn over the element, or repeated round its centre; a rectangle or polygon filled, outlined or
	// blurring what's behind it; or a line's points stroked.
	void Shape( Panel panel, UiElement e, Vector2 size )
	{
		if ( e.Shape is not { } shape ) return;
		bool glass = !float.IsNaN( shape.BlurLightness );
		if ( shape.Shape is not null )
		{
			if ( glass && _ui.VectorShape( shape.Shape ) is { } behind )
			{
				var rect = new Rect( 0, size );
				if ( shape.KeepsAspect && !shape.Expands && behind.LayoutRect is { z: > 0, w: > 0 } own )
				{
					var fitted = new Vector2( own.z, own.w ) * MathF.Min( size.x / own.z, size.y / own.w );
					rect = new Rect( (size - fitted) * 0.5f, fitted );
				}
				if ( UiShapes.Outline( behind, rect.Size, shape.Expands, MaxOutline ) is { } outline )
				{
					Glass( Box( panel, rect ), shape.BlurLightness, e.Color.a, outline, rect.Size );
					return;
				}
				// One with too many corners to blur within is only dimmed.
				ShapeLayer( panel, shape.Shape, new Rect( 0, size ), new Color( 0, 0, 0, 0.35f * e.Color.a ), 0, shape.KeepsAspect, shape.Expands );
				return;
			}
			if ( !shape.Repeats ) { ShapeLayer( panel, shape.Shape, new Rect( 0, size ), e.Color, 0, shape.KeepsAspect, shape.Expands ); return; }
			int count = Repeat( e ) is { } n and > 0 ? n : shape.Copies + 1;
			float step = count != shape.Copies + 1 ? 360f / count : shape.StepAngle;
			if ( _ui.VectorShape( shape.Shape ) is not { Paths.Count: > 0 } vector ) return;
			// All in one layer: each in its own would be moved to whole screen pixels by itself, off the circle they stand on.
			var layer = new Panel();
			panel.AddChild( layer );
			var tint = e.Color;
			var copySize = size;
			void Draw()
			{
				var room = Concentric( layer, size, new Vector2( shape.Spacing * 2 + copySize.Length ) );
				var copies = Enumerable.Range( 0, count ).Select( i =>
				{
					float angle = shape.StartAngle + step * i, turn = angle * MathF.PI / 180;
					return (room * 0.5f + new Vector2( MathF.Sin( turn ), -MathF.Cos( turn ) ) * shape.Spacing, shape.TurnsCopies ? angle : 0);
				} );
				Svg( layer, UiShapes.CopiesSvg( vector, room, copies, copySize, shape.KeepsAspect, shape.Expands ), room, tint, keep: false );
			}
			Draw();
			Register( Tints, e, (tint, c => { tint = c; layer.Style.BackgroundTint = c; }) );
			Register( Thickness, e, across =>
			{
				across = MathF.Round( across * 20 ) / 20;
				if ( copySize == new Vector2( across ) ) return;
				copySize = new Vector2( across );
				Draw();
			} );
			return;
		}
		if ( shape.IsRectangle )
		{
			var round = shape.CornerRadii;
			if ( round != default ) panel.Style.Set( "border-radius", $"{Px( round.x )} {Px( round.y )} {Px( round.z )} {Px( round.w )}" );
			if ( glass ) Glass( panel, shape.BlurLightness, e.Color.a, null, size );
			else if ( shape.FillMode == 0 ) panel.Style.Set( "border", $"{Px( MathF.Max( shape.LineWidth, 1 ) )} solid {Css( e.Color )}" );
			else
			{
				panel.Style.BackgroundColor = e.Color;
				Register( Meters, e, share => panel.Style.Width = Length.Pixels( size.x * Math.Clamp( share, 0, 1 ) ) );
			}
			return;
		}
		if ( shape.IsPolygon || shape.IsCircle )
		{
			if ( glass )
			{
				bool circle = shape.IsCircle || shape.Sides < 3 || shape.Sides > MaxOutline;
				if ( circle ) panel.Style.Set( "border-radius", "50%" );
				Glass( panel, shape.BlurLightness, e.Color.a, circle ? null : UiShapes.PolygonCorners( shape, size ), size );
				return;
			}
			var lineWidth = LineWidth( e );
			var layer = new Panel();
			panel.AddChild( layer );
			var tint = e.Color;
			float progress = shape.Progress;
			// Drawn afresh as it changes, in steps too fine to see, and not kept: there's no end of them.
			void Draw()
			{
				// Room for half its line past the element on every side.
				var room = Concentric( layer, size, size + MathF.Max( lineWidth ?? shape.LineWidth, 1 ) + 2 );
				Svg( layer, UiShapes.PolygonSvg( shape, size, Color.White, progress, lineWidth, (room - size) * 0.5f ), room, tint, keep: false );
			}
			Draw();
			Register( Meters, e, share =>
			{
				share = MathF.Round( Math.Clamp( share, 0, 1 ) * 360 ) / 360;
				if ( share == progress ) return;
				progress = share;
				Draw();
			} );
			Register( Thickness, e, across =>
			{
				across = MathF.Round( across * 20 ) / 20;
				if ( across == lineWidth ) return;
				lineWidth = across;
				Draw();
			} );
			Register( Tints, e, (tint, c => { tint = c; layer.Style.BackgroundTint = c; }) );
			return;
		}
		if ( shape.IsLine && LineWidth( e ) is { } width ) shape = shape with { LineWidth = width };
		if ( shape.IsLine && shape.LineWidth > 0 )
		{
			// Its points are in the element's design pixels, so a resized element stretches them with it.
			var stretch = new Vector2( e.Size.x > 0 ? size.x / e.Size.x : 1, e.Size.y > 0 ? size.y / e.Size.y : 1 );
			var (svg, area) = UiShapes.LineSvg( shape, size, Color.White, stretch, Dashes( e ) );
			// Clipped from the right, so it can be drawn shorter as a meter.
			var clip = Box( panel, new Rect( area.x, area.y, area.z, area.w ) );
			clip.Style.Overflow = OverflowMode.Hidden;
			Svg( Box( clip, new Rect( 0, 0, area.z, area.w ) ), svg, new Vector2( area.z, area.w ), e.Color );
			Register( Meters, e, share => clip.Style.Width = Length.Pixels( area.z * Math.Clamp( share, 0, 1 ) ) );
		}
	}

	// One copy of a shape asset over an area of its element, turned about its centre.
	Panel ShapeLayer( Panel panel, string name, Rect area, Color tint, float degrees, bool keepsAspect, bool expands )
	{
		if ( _ui.VectorShape( name ) is not { Paths.Count: > 0 } vector ) return null;
		// Grown or stretched to the area, it's drawn a little past it, so strokes along its edges aren't cut in half.
		float bleed = expands || !keepsAspect ? UiShapes.Bleed( vector ) : 0;
		var layer = Box( panel, new Rect( area.Position - bleed, area.Size + bleed * 2 ) );
		Svg( layer, UiShapes.Svg( vector, keepsAspect, area.Size, expands, bleed ), area.Size + bleed * 2, tint );
		if ( degrees != 0 ) layer.Style.Set( "transform", string.Create( CultureInfo.InvariantCulture, $"rotate({degrees}deg)" ) );
		return layer;
	}

	/// <summary>A vector shape asset drawn into a panel, tinted; false where there's no such shape.</summary>
	public bool SetShape( Panel panel, string name, Vector2 size, Color tint )
	{
		if ( _ui.VectorShape( name ) is not { Paths.Count: > 0 } vector ) return false;
		Svg( panel, UiShapes.Svg( vector ), size, tint );
		return true;
	}

	/// <summary>A vector shape asset's size, from its layout rect; null where there's no such shape.</summary>
	public Vector2? ShapeSize( string name ) =>
		_ui.VectorShape( name ) is { Paths.Count: > 0 } vector ? new Vector2( vector.LayoutRect.z, vector.LayoutRect.w ) : null;

	// An SVG drawn at the screen's pixels, or at a few times its size in design pixels where they aren't known, so it stays
	// sharp, and hairlines whole, however the HUD is scaled; with smaller levels beneath for where it's drawn smaller.
	void Svg( Panel panel, string svg, Vector2 size, Color tint, bool keep = true )
	{
		float oversample = PixelScale > 0 ? PixelScale : 4;
		int w = Math.Clamp( (int)MathF.Ceiling( size.x * oversample - 0.01f ), 1, 4096 ), h = Math.Clamp( (int)MathF.Ceiling( size.y * oversample - 0.01f ), 1, 4096 );
		var key = $"svg|{w}x{h}|{svg}";
		if ( !_textures.TryGetValue( key, out var texture ) )
		{
			try { texture = Sandbox.Bitmap.CreateFromSvgString( svg, w, h )?.ToTexture( true ); }
			catch ( Exception ex ) { Log.Warning( $"Couldn't draw a UI shape: {ex.Message}" ); }
			if ( keep ) _textures[key] = texture;
		}
		if ( texture is null ) return;
		panel.Style.BackgroundImage = texture;
		panel.Style.BackgroundSizeX = Length.Percent( 100 );
		panel.Style.BackgroundSizeY = Length.Percent( 100 );
		panel.Style.BackgroundRepeat = BackgroundRepeat.NoRepeat;
		panel.Style.BackgroundTint = tint;
	}

	static string Px( float pixels ) => string.Create( CultureInfo.InvariantCulture, $"{pixels}px" );

	// Background colour or gradient, and an outline; a nine slice frame drawn as a thin border in the element's colour.
	// A plain fill element with no style fills its rect in its own colour.
	static void Fill( Panel panel, UiElement e )
	{
		if ( e.Fill is not { } fill )
		{
			panel.Style.BackgroundColor = e.Color;
			return;
		}
		if ( fill.DrawBackground )
			panel.Style.BackgroundColor = Multiply( fill.BackgroundGradient?[0] ?? fill.Background, e.Color );
		var frame = fill.DrawOutline ? Multiply( fill.OutlineGradient?[0] ?? fill.Outline, e.Color )
			: fill.Slice9 is not null ? e.Color : (Color?)null;
		if ( frame is { } color )
			panel.Style.Set( "border", $"1px solid {Css( color )}" );
	}

	static Color Multiply( Color a, Color b ) => new( a.r * b.r, a.g * b.g, a.b * b.b, a.a * b.a );

	static string Css( Color c ) => string.Create( CultureInfo.InvariantCulture,
		$"rgba({(int)(c.r * 255)}, {(int)(c.g * 255)}, {(int)(c.b * 255)}, {c.a})" );
}
