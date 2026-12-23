using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Ui;

/// <summary>
/// Reads the game's UI assets: element widgets, their styles, texture mappings, flow graphs and screens,
/// and Scaleform movies. Assets are read once and shared; one library per database.
/// Assets are listed by the engine's root type names, then read by the fields they carry, so a version that names or
/// extends a type differently still reads, and one whose assets don't have those fields (or can't be read) gives nothing.
/// </summary>
public sealed class UiLibrary
{
	readonly AssetDatabase _db;
	readonly string[] _roots;
	readonly object _lock = new();
	readonly Dictionary<string, UiWidget> _widgets = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, UiGraph> _graphs = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<EbxObject, object> _styles = new( ReferenceEqualityComparer.Instance );
	readonly Dictionary<Guid, EbxPartition> _partitions = new();
	Dictionary<string, UiTextureRegion> _regions;
	readonly Dictionary<string, UiFont> _fonts = new( StringComparer.Ordinal );
	readonly Dictionary<string, Dictionary<string, UiIcon>> _icons = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, List<UiFont>> _movieFonts = new( StringComparer.OrdinalIgnoreCase );
	Dictionary<string, (string Font, string Collection)> _fontNames;
	Color[] _palette;

	UiLibrary( AssetDatabase db )
	{
		_db = db;
		_roots = db.Conventions.UiRoots;
	}

	public static UiLibrary Of( AssetDatabase db ) => db.Extension( d => new UiLibrary( d ) );

	public IReadOnlyList<string> WidgetNames => Find( "UIWidgetBlueprint" );
	public IReadOnlyList<string> ScreenNames => Find( "UIScreenAsset" );
	public IReadOnlyList<string> GraphNames => Find( "UIGraphAsset" );

	List<string> Find( string type ) => _roots.SelectMany( root => _db.FindByRootType( root, type ) ).Distinct( StringComparer.OrdinalIgnoreCase ).ToList();

	EbxObject Root( string name )
	{
		try { return _db.GetPartition( name )?.Root; }
		catch ( Exception e ) { _db.Log?.Invoke( $"Couldn't read {name}: {e.Message}" ); return null; }
	}

	/// <summary>A widget blueprint by name: an object whose data has layers of elements. Null where it isn't one.</summary>
	public UiWidget Widget( string name )
	{
		lock ( _lock )
		{
			if ( _widgets.TryGetValue( name, out var cached ) ) return cached;
			var root = Root( name );
			var widget = EbxObject.From( root?["Object"] )?["Layers"] is List<object> ? ReadWidget( root ) : null;
			_widgets[name] = widget;
			return widget;
		}
	}

	/// <summary>A flow graph or screen by name: nodes and the connections between them. Null where it isn't one.</summary>
	public UiGraph Graph( string name )
	{
		lock ( _lock )
		{
			if ( _graphs.TryGetValue( name, out var cached ) ) return cached;
			var root = Root( name );
			var graph = root?["Nodes"] is List<object> && root["Connections"] is List<object> ? ReadGraph( root ) : null;
			_graphs[name] = graph;
			return graph;
		}
	}

	/// <summary>The texture and region a texture id names, from every texture mapping asset.</summary>
	public UiTextureRegion Texture( string id )
	{
		if ( string.IsNullOrEmpty( id ) ) return null;
		lock ( _lock )
		{
			_regions ??= ReadTextureMappings();
			return _regions.GetValueOrDefault( id );
		}
	}

	public IReadOnlyDictionary<string, UiTextureRegion> TextureRegions
	{
		get { lock ( _lock ) return _regions ??= ReadTextureMappings(); }
	}

	/// <summary>
	/// A font by the name a font style gives: an alias a font mapping collection maps to a font's own name, or that name.
	/// Read from the first movie that defines it, trying the movies named most like the collection first. Null where none does.
	/// </summary>
	public UiFont Font( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		lock ( _lock )
		{
			if ( _fonts.TryGetValue( name, out var cached ) ) return cached;
			// A font asset holding a TrueType font, when font styles name one per language.
			if ( TrueType( name ) is { } trueType ) return _fonts[name] = trueType;
			_fontNames ??= ReadFontNames();
			var (font, collection) = _fontNames.GetValueOrDefault( name, (name, "") );
			UiFont found = null;
			foreach ( var movie in MovieCandidates().OrderByDescending( m => SharedPrefix( m, collection ) ) )
			{
				if ( !_movieFonts.TryGetValue( movie, out var fonts ) )
					_movieFonts[movie] = fonts = Movie( movie ) is { } m ? UiFonts.Read( m ) : new List<UiFont>();
				found = fonts.FirstOrDefault( f => string.Equals( f.Name, font, StringComparison.OrdinalIgnoreCase ) );
				if ( found is not null ) break;
			}
			_fonts[name] = found;
			return found;
		}
	}

	UiFont TrueType( string name )
	{
		if ( !_db.Ebx.ContainsKey( name ) || Root( name ) is not { Type: "UITtfAsset" } asset ) return null;
		if ( asset["FontResource"] is not ulong rid || !_db.ResByRid.TryGetValue( rid, out var res ) ) return null;
		try { return UiTrueType.Read( _db.GetResData( res ), asset.Get<string>( "FontFamilyName" ) ?? name, asset.Get( "Bold", false ), asset.Get( "Italic", false ) ); }
		catch ( Exception e ) { _db.Log?.Invoke( $"Couldn't read font {name}: {e.Message}" ); return null; }
	}

	// Movies are assets whose movie is a resource of the same name.
	IEnumerable<string> MovieCandidates() => _db.Res.Keys.Where( n => _db.Ebx.ContainsKey( n ) && _roots.Any( r => n.StartsWith( r, StringComparison.OrdinalIgnoreCase ) ) );

	/// <summary>The aliases mapped by the same collection as a font alias, that one included.</summary>
	public IReadOnlyList<string> FontAliasesBeside( string alias )
	{
		if ( string.IsNullOrEmpty( alias ) ) return Array.Empty<string>();
		lock ( _lock )
		{
			_fontNames ??= ReadFontNames();
			if ( !_fontNames.TryGetValue( alias, out var mapped ) ) return Array.Empty<string>();
			return _fontNames.Where( n => n.Value.Collection == mapped.Collection ).Select( n => n.Key ).ToList();
		}
	}

	static int SharedPrefix( string a, string b )
	{
		int n = 0;
		while ( n < a.Length && n < b.Length && char.ToLowerInvariant( a[n] ) == char.ToLowerInvariant( b[n] ) ) n++;
		return n;
	}

	// Aliases to font names, from collections of mappings that carry both; the game's preferred collections first.
	Dictionary<string, (string Font, string Collection)> ReadFontNames()
	{
		var names = new Dictionary<string, (string Font, string Collection)>( StringComparer.Ordinal );
		var preferred = _db.Conventions.UiFontCollections;
		var collections = Find( "UIFontMappingCollection" )
			.OrderBy( c => Array.FindIndex( preferred, p => string.Equals( p, c, StringComparison.OrdinalIgnoreCase ) ) is var i and >= 0 ? i : int.MaxValue );
		foreach ( var collection in collections )
		{
			foreach ( var mapping in Root( collection )?.GetArray( "Fonts" ).Select( EbxObject.From ) ?? Enumerable.Empty<EbxObject>() )
			{
				if ( mapping?.Get<string>( "FontLongName" ) is not { Length: > 0 } font ) continue;
				// One alias, or a list of them.
				var aliases = mapping["ScaleformFontName"] switch
				{
					string one => new[] { one },
					List<object> many => many.OfType<string>().ToArray(),
					_ => Array.Empty<string>(),
				};
				foreach ( var alias in aliases ) if ( alias.Length > 0 ) names.TryAdd( alias, (font, collection) );
			}
		}
		return names;
	}

	/// <summary>The Scaleform movie of an asset that names one (a UIAsset or UIWidgetAsset).</summary>
	/// <summary>
	/// The icons of a movie's icon sheet (an exported sprite with a labelled frame for each), by label, with the image each
	/// is cut from named as a texture: the movie's folder holds them. Empty where there are none.
	/// </summary>
	public IReadOnlyDictionary<string, UiIcon> Icons( string movie, string sprite )
	{
		var key = $"{movie}|{sprite}";
		lock ( _lock )
		{
			if ( _icons.TryGetValue( key, out var cached ) ) return cached;
			var icons = new Dictionary<string, UiIcon>( StringComparer.OrdinalIgnoreCase );
			if ( Movie( movie ) is { } m )
				foreach ( var (label, icon) in UiIcons.Read( m, sprite ) )
				{
					var image = $"{movie}/{icon.Image}";
					if ( !_db.Res.ContainsKey( image ) ) image = _db.Res.Keys.FirstOrDefault( k => k.EndsWith( "/" + icon.Image, StringComparison.OrdinalIgnoreCase ) );
					if ( image is not null ) icons[label] = icon with { Image = image };
				}
			return _icons[key] = icons;
		}
	}

	public UiMovie Movie( string name )
	{
		var root = Root( name );
		if ( root?["SwfMovieResource"] is not ulong rid || !_db.ResByRid.TryGetValue( rid, out var res ) ) return null;
		var data = _db.GetResData( res );
		if ( data is not { Length: >= 8 } || data[1] != 'F' || data[2] != 'X' ) return null;
		var movie = new UiMovie
		{
			Name = root.Get<string>( "Name" ) ?? name,
			Compressed = data[0] == 'C',
			Version = data[3],
			Length = BitConverter.ToInt32( data, 4 ),
			Data = data,
		};
		foreach ( var e in root.GetArray( "WidgetEvents" ).Select( EbxObject.From ).Where( e => e is not null ) )
			movie.Events.Add( (e.Get<string>( "Name" ), e.Get( "Query", 0 ), e.Get( "IsOutput", false )) );
		return movie;
	}

	UiWidget ReadWidget( EbxObject blueprint )
	{
		var data = EbxObject.From( blueprint["Object"] );
		var widget = new UiWidget
		{
			Name = blueprint.Get<string>( "Name" ),
			Kind = data?.Type,
			Size = Vec2( data?.GetObject( "Size" ), "X", "Y" ),
			Backdrop = data is not null && ColorOf( data.GetObject( "BackgroundColor" ) ) is { } backdrop && data.Get<string>( "ShapeId" ) is { Length: > 0 } shape
				? new UiBackdrop( backdrop, shape, Vec2( data.GetObject( "Expand" ), "x", "y" ) )
				{
					Scanlines = Scanlines( data, "Scanline" ),
					Bands = Scanlines( data, "ColorScanline" ),
				}
				: null,
			Source = blueprint,
		};
		var feeds = new UiColorFeeds( blueprint, i => Paletted( Color.White, i ) );
		foreach ( var l in data?.GetArray( "Layers" ).Select( EbxObject.From ) ?? Enumerable.Empty<EbxObject>() )
		{
			if ( l is null ) continue;
			var layer = new UiLayer { Name = l.Get<string>( "LayerName" ) ?? l.Get<string>( "InternalLayerName" ), Visible = l.Get( "Visible", true ) };
			foreach ( var e in l.GetArray( "Elements" ).Select( EbxObject.From ) )
				if ( e is not null ) layer.Elements.Add( ReadElement( e, feeds ) );
			widget.Layers.Add( layer );
		}
		return widget;
	}

	// Elements are told apart by what they carry, so element types a version names or extends its own way read as
	// the kind they are. A dummy's "DrawBackGround" is told from a fill's "DrawBackground" by case.
	UiElement ReadElement( EbxObject e, UiColorFeeds feeds, int depth = 0 )
	{
		bool Has( string field ) => e.Fields.ContainsKey( field );
		var style = Deref( e["Style"] );
		var expansion = e.GetObject( "Expansion" );
		var mapped = e.GetObject( "Texture" );
		var kind = Has( "Blueprint" ) ? UiElementKind.Widget
			: Has( "FracProperty" ) ? UiElementKind.Statbar
			: Has( "Action" ) && Has( "Text" ) ? UiElementKind.Button
			: Has( "FontStyle" ) && Has( "Text" ) && !Has( "TextureId" ) ? UiElementKind.Text
			: (Has( "TextureId" ) || mapped is not null) && Has( "UVRect" ) ? UiElementKind.Bitmap
			: Has( "Movie" ) || Has( "VideoPlayerIdentifier" ) ? UiElementKind.Video
			: Has( "SvgImage" ) || (Has( "Image" ) && Has( "RasterizeOnSizeChanged" )) ? UiElementKind.Image
			: Has( "Elements" ) && Has( "Shape" ) ? UiElementKind.Container
			: Has( "FillMode" ) || Has( "LineWidth" ) || Has( "Shape" ) || Has( "StaticPoints" ) || Has( "DashWidth" ) || Has( "Sides" ) || e.Type == "CircleElementData" ? UiElementKind.Shape
			: e.Fields.Keys.Contains( "DrawBackground", StringComparer.Ordinal ) || e.Type is "FillElementData" or "WSUIElementFillEntityData" ? UiElementKind.Fill
			: Has( "DrawBackGround" ) ? UiElementKind.Dummy
			: Has( "Elements" ) ? UiElementKind.Container
			: UiElementKind.Other;

		var (rotation, pivot, z) = Rotation( e );
		var color = ElementColor( e );
		var fed = feeds.Of( e );
		if ( fed?.Color is { } given ) color = given.WithAlpha( color.a );
		var element = new UiElement
		{
			Kind = kind,
			Type = e.Type,
			DrawsBackdrop = kind == UiElementKind.Dummy && e.Get( "DrawBackGround", false ),
			InstanceName = e.Get<string>( "InstanceName" ),
			Visible = e.Get( "Visible", true ),
			LayoutMode = e.Get( "LayoutMode", 0 ),
			Position = Vec2( e.GetObject( "Position" ), "X", "Y" ),
			Size = Vec2( e.GetObject( "Size" ), "X", "Y" ),
			Anchor = Vec2( e.GetObject( "Anchor" ), "X", "Y" ),
			Offset = Vec2( e.GetObject( "Offset" ), "X", "Y" ),
			Expansion = expansion is null ? default : new Vector4( expansion.Get( "X", 0f ), expansion.Get( "Y", 0f ), expansion.Get( "Width", 0f ), expansion.Get( "Height", 0f ) ),
			Rotation = rotation,
			RotationPivot = pivot,
			Z = z,
			Color = Paletted( color, e.Get( "PaletteIndex", 0 ) ),
			ColorField = fed?.Field ?? 0,
			GivenColors = kind == UiElementKind.Widget ? feeds.Given( e ) : null,
			Text = ReadText( e ),
			FontStyle = FontStyle( e["FontStyle"], e["FontEffect"] ),
			TextureId = e.Get<string>( "TextureId" ) is { Length: > 0 } id ? id : MappedId( mapped ),
			Texture = TextureName( mapped?["TextureRef"] ),
			UvRect = e.GetObject( "UVRect" ) is { } uv ? new Vector4( uv.Get( "x", 0f ), uv.Get( "y", 0f ), uv.Get( "z", 1f ), uv.Get( "w", 1f ) ) : new Vector4( 0, 0, 1, 1 ),
			DistanceField = e.Get( "DistanceField", false ),
			Fill = style?.Fields.ContainsKey( "FillData" ) == true ? FillStyle( style["FillData"] ) : FillStyle( style ),
			ButtonStyle = style?.Fields.ContainsKey( "FillDataNormal" ) == true ? ButtonStyle( style ) : null,
			WidgetName = Partition( e["Blueprint"] ) is { } p ? p.Root?.Get<string>( "Name" ) : null,
			Shape = kind == UiElementKind.Shape ? ShapeOf( e ) : null,
			Image = kind == UiElementKind.Image ? NameOf( e["SvgImage"] ) ?? NameOf( e["Image"] ) : null,
			ImagePadding = e.GetObject( "SvgImagePadding" ) is { } pad ? new Vector4( pad.Get( "x", 0f ), pad.Get( "y", 0f ), pad.Get( "z", 0f ), pad.Get( "w", 0f ) ) : default,
			Source = e,
		};
		if ( depth < 32 )
			foreach ( var child in e.GetArray( "Elements" ).Select( EbxObject.From ) )
				if ( child is not null ) element.Children.Add( ReadElement( child, feeds, depth + 1 ) );
		return element;
	}

	// A vector shape element's shape asset and its repeats, a rectangle's fill and rounding, or a line's points and dashes.
	UiShapeElement ShapeOf( EbxObject e )
	{
		bool Has( string field ) => e.Fields.ContainsKey( field );
		float Number( string field, float fallback = 0 ) => UiShapes.Number( e[field], fallback );
		float lightness = Deref( e["BlurLightnessSettings"] ) is { } blur ? UiShapes.Number( blur["Lightness"], 1 ) : float.NaN;
		bool isPolygon = Has( "Sides" );
		bool isCircle = e.Type == "CircleElementData";
		bool isRepeat = Has( "Copies" );
		bool isLine = Has( "StaticPoints" );
		int fillMode = (int)Number( "FillMode" );
		bool blurs = fillMode == 2 || !float.IsNaN( lightness ) || e.Get( "BlurredBackground", false );
		var shape = new UiShapeElement
		{
			Shape = NameOf( e["Shape"] ),
			KeepsAspect = e.Get( "KeepAspectRatio", isRepeat ),
			Repeats = isRepeat,
			Copies = (int)Number( "Copies" ),
			StartAngle = Number( "StartAngle" ),
			StepAngle = Number( "RotationAngle" ),
			Spacing = Number( "Spacing" ),
			TurnsCopies = e.Get( "InheritRotation", false ),
			Expands = e.Get( "UseExpansion", false ),
			IsRectangle = !isPolygon && !isCircle && Has( "CornerRoundness" ),
			FillMode = fillMode,
			CornerRadius = Number( "CornerRoundness" ),
			CornerRadii = e.Get( "UseSeparateCornerRoundness", false )
				? new Vector4( Number( "TopLeftCornerRoundness" ), Number( "TopRightCornerRoundness" ), Number( "BottomRightCornerRoundness" ), Number( "BottomLeftCornerRoundness" ) )
				: new Vector4( Number( "CornerRoundness" ) ),
			IsPolygon = isPolygon,
			IsCircle = isCircle,
			Sides = (int)Number( "Sides" ),
			PolygonFilled = e.Get( "Fill", false ) || fillMode == 1,
			Radius = isPolygon && !e.Get( "FitToSize", true ) ? Number( "Radius" ) : 0,
			PolygonRotated = e.Get( "Rotate", false ),
			ProgressStartAngle = Number( "ProgressStartAngle" ),
			ProgressReverse = e.Get( "ProgressReverseDirection", false ),
			IsLine = isLine,
			LineWidth = Number( "LineWidth" ),
			DashWidth = Number( "DashWidth" ),
			DashGap = Number( "DashGap" ),
			DashType = (int)Number( "DashType" ),
			Progress = Number( "Progress", 1 ),
			BlurLightness = !blurs ? float.NaN : float.IsNaN( lightness ) ? 1 : lightness,
		};
		foreach ( var p in e.GetArray( "StaticPoints" ).Select( EbxObject.From ) )
			if ( p is not null ) shape.Points.Add( new Vector2( UiShapes.Number( p["x"] ), UiShapes.Number( p["y"] ) ) );
		return shape;
	}

	/// <summary>A vector shape asset by name, read once.</summary>
	public UiVectorShape VectorShape( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		lock ( _shapes )
		{
			if ( _shapes.TryGetValue( name, out var cached ) ) return cached;
			UiVectorShape shape = null;
			try { shape = UiShapes.Read( Root( name ) ); }
			catch ( Exception ex ) { _db.Log?.Invoke( $"Couldn't read shape {name}: {ex.Message}" ); }
			return _shapes[name] = shape;
		}
	}

	/// <summary>An SVG image asset by name, read once; null where it isn't one.</summary>
	public UiSvgImage SvgImage( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		lock ( _images )
		{
			if ( _images.TryGetValue( name, out var cached ) ) return cached;
			UiSvgImage image = null;
			try { if ( Root( name )?["Resource"] is ulong rid && _db.ResByRid.TryGetValue( rid, out var res ) ) image = UiSvgImages.Read( name, _db.GetResData( res ) ); }
			catch ( Exception ex ) { _db.Log?.Invoke( $"Couldn't read image {name}: {ex.Message}" ); }
			return _images[name] = image;
		}
	}

	readonly Dictionary<string, UiSvgImage> _images = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, UiVectorShape> _shapes = new( StringComparer.OrdinalIgnoreCase );

	// Euler angles in a UIElementTransform, or a LinearTransform's turn in the screen's plane, and the pivot either turns about.
	static (Vector3 Rotation, Vector3 Pivot, float Z) Rotation( EbxObject e )
	{
		if ( e.GetObject( "UIElementTransform" ) is { } t )
			return (Vec3( t.GetObject( "Rotation" ) ), Vec3( t.GetObject( "RotationPivot" ) ), t.Get( "Z", 0f ));
		var right = Vec3( e.GetObject( "Transform" )?.GetObject( "right" ) );
		float angle = right == default ? 0 : MathF.Atan2( right.y, right.x ) * 180 / MathF.PI;
		return (new Vector3( 0, 0, angle ), Vec3( e.GetObject( "TransformPivot" ) ), 0);
	}

	// An element's colour tinted by the palette entry it names; entry 0, or a game without a palette, leaves it as it is.
	Color Paletted( Color color, int index )
	{
		if ( index <= 0 ) return color;
		_palette ??= ReadPalette();
		if ( index >= _palette.Length ) return color;
		var tint = _palette[index];
		return new Color( color.r * tint.r, color.g * tint.g, color.b * tint.b, color.a );
	}

	// The colours of the first colour palette, in its first (default) set. They're stored linear, and drawn as screen colours.
	Color[] ReadPalette()
	{
		static float Screen( float linear ) => Math.Clamp( linear <= 0.0031308f ? linear * 12.92f : 1.055f * MathF.Pow( linear, 1 / 2.4f ) - 0.055f, 0, 1 );
		foreach ( var name in Find( "UIColorPalette" ) )
		{
			var set = Root( name )?.GetArray( "Colors" ).Select( EbxObject.From ).FirstOrDefault( c => c is not null );
			if ( set?.GetArray( "Colors" ) is not { Count: > 0 } colors ) continue;
			return colors.Select( EbxObject.From )
				.Select( c => c is null ? Color.White : new Color( Screen( c.Get( "x", 1f ) ), Screen( c.Get( "y", 1f ) ), Screen( c.Get( "z", 1f ) ) ) ).ToArray();
		}
		return Array.Empty<Color>();
	}

	// A UIElementColor, or an rgb Vec3 beside an Alpha.
	static Color ElementColor( EbxObject e )
	{
		var color = e.GetObject( "Color" );
		if ( ColorOf( color ) is { } c ) return c;
		if ( color?.Fields.ContainsKey( "x" ) != true ) return Color.White;
		return new Color( color.Get( "x", 1f ), color.Get( "y", 1f ), color.Get( "z", 1f ), e.Get( "Alpha", 1f ) );
	}

	// Text is a UIElementText (a localization id or entries), or literal text on the element with a localized string id beside it.
	UiText ReadText( EbxObject e )
	{
		if ( e.GetObject( "Text" ) is { } t )
		{
			var text = new UiText
			{
				Sid = t.Get<string>( "Sid" ),
				HorizontalAlignment = t.Get( "HorizonalAlignment", t.Get( "HorizontalAlignment", 0 ) ),
				VerticalAlignment = t.Get( "VerticalAlignment", 0 ),
				Multiline = t.Get( "Multiline", false ),
				WordWrap = t.Get( "Wordwrap", false ),
			};
			foreach ( var entry in t.GetArray( "Entries" ).Select( EbxObject.From ) )
				if ( entry?.Get<string>( "Text" ) is { Length: > 0 } s ) text.Entries.Add( (s, entry.Get( "UseLocalization", false )) );
			return text;
		}
		if ( e["Text"] is not string literal ) return null;
		var id = Deref( e["LocalizedStringId"] ) ?? Deref( e["LocalizedString"] );
		// TextElementData uses UIElementAlignment (0 center, 1 top, 2 bottom, 3 left, 4 right); normalize to 0 left/top, 1 right/bottom, 2 center.
		int hAlign = e.Get( "HorizontalAlignment", 3 ) switch { 3 => 0, 4 => 1, 0 => 2, var v => v };
		int vAlign = e.Get( "VerticalAlignment", 1 ) switch { 1 => 0, 2 => 1, 0 => 2, var v => v };
		var plain = new UiText
		{
			Sid = id?.Get<string>( "Sid" ) ?? "",
			SidHash = id?["StringHash"] is int hash ? (uint)hash : e.Get( "StaticStringIdHash", 0u ),
			HorizontalAlignment = hAlign,
			VerticalAlignment = vAlign,
			Multiline = e.Get( "Multiline", false ),
			WordWrap = e.Get( "WordWrap", false ),
		};
		if ( literal.Length > 0 ) plain.Entries.Add( (literal, false) );
		return plain;
	}

	// A texture id is a name, or a hash the mappings key by.
	static string MappedId( EbxObject mapped ) => mapped?["Id"] switch
	{
		string { Length: > 0 } s => s,
		int i and not 0 => i.ToString( System.Globalization.CultureInfo.InvariantCulture ),
		_ => null,
	};

	// A texture named by a pointer to its asset, or by its resource id.
	string TextureName( object value ) => value switch
	{
		EbxPointer { External: not null } => NameOf( value ),
		ulong rid and not 0 when _db.ResByRid.TryGetValue( rid, out var res ) => res.Name,
		_ => null,
	};

	UiFontStyle FontStyle( object value, object effect = null )
	{
		// A style holds a definition per display (Hd, Sd...), or is a definition itself.
		if ( Deref( value ) is not { } style ) return null;
		var effectObj = Deref( effect );
		UiFontStyle baseStyle;
		if ( _styles.TryGetValue( style, out var cached ) ) baseStyle = cached as UiFontStyle;
		else
		{
			var def = Deref( style["Hd"] ) ?? Deref( style["Sd"] ) ?? style;
			// The font is a named font and size, or a size and the font asset per language (the first being the default).
			var lookup = def.GetArray( "FontLookup" ).Select( Deref ).FirstOrDefault( l => l?.Get<string>( "FontAssetPath" ) is { Length: > 0 } );
			if ( def["Font"] is not EbxObject && !def.Fields.ContainsKey( "PointSize" ) ) return null;
			var font = def?.GetObject( "Font" );
			UiTextGlow glow = null;
			UiTextShadow shadow = null;
			foreach ( var filter in def.GetArray( "Filters" ).Select( Deref ) ?? Enumerable.Empty<EbxObject>() )
			{
				if ( filter is null ) continue;
				var blur = new Vector2( filter.Get( "X", 0f ), filter.Get( "Y", 0f ) );
				var color = ColorOf( filter.GetObject( "Color" ) ) ?? Color.Black;
				// A drop shadow is a coloured blur set off by an angle and distance; a glow is a coloured blur in place.
				if ( filter.Fields.ContainsKey( "Distance" ) )
					shadow ??= new UiTextShadow( blur, color, filter.Get( "Strength", 1f ), filter.Get( "Angle", 0f ), filter.Get( "Distance", 0f ) );
				else if ( filter.Fields.ContainsKey( "Color" ) ) glow ??= new UiTextGlow( blur, color, filter.Get( "Strength", 1f ) );
			}
			baseStyle = new UiFontStyle
			{
				Name = style.Get<string>( "Name" ),
				Font = font?.Get<string>( "ScaleformFontName" ) ?? lookup?.Get<string>( "FontAssetPath" ),
				Size = font?.Get( "FontSize", 0f ) ?? def.Get( "PointSize", 0f ),
				LetterSpacing = def.Get( "LetterSpacing", 0f ),
				RowSpacing = def.Get( "RowSpacing", 0 ),
				Color = ColorOf( def.GetObject( "Color" ) ) ?? ColorOf( style.GetObject( "Color" ) ) ?? Color.White,
				Glow = glow,
				Shadow = shadow,
			};
			_styles[style] = baseStyle;
		}
		if ( baseStyle is null || baseStyle.Glow is not null || baseStyle.Shadow is not null || effectObj?.Get<string>( "EffectScript" ) is not { Length: > 0 } script )
			return baseStyle;
		var effectGlow = ParseFontEffect( script );
		if ( effectGlow is null ) return baseStyle;
		return new UiFontStyle
		{
			Name = baseStyle.Name,
			Font = baseStyle.Font,
			Size = baseStyle.Size,
			LetterSpacing = baseStyle.LetterSpacing,
			RowSpacing = baseStyle.RowSpacing,
			Color = baseStyle.Color,
			Glow = effectGlow,
			Shadow = baseStyle.Shadow,
		};
	}

	// A font effect script that smears a dark outline behind the glyph: pick its brush size and colour as a soft halo.
	static UiTextGlow ParseFontEffect( string script )
	{
		Color? color = null;
		float brush = 0;
		foreach ( var raw in script.Split( '\n' ) )
		{
			var line = raw.Trim();
			if ( line.StartsWith( "SetGlyphColor ", StringComparison.OrdinalIgnoreCase ) && color is null )
			{
				var hex = line["SetGlyphColor ".Length..].Trim();
				if ( hex.StartsWith( "0x", StringComparison.OrdinalIgnoreCase ) && uint.TryParse( hex[2..], System.Globalization.NumberStyles.HexNumber, null, out var argb ) )
					color = new Color( ((argb >> 16) & 0xFF) / 255f, ((argb >> 8) & 0xFF) / 255f, (argb & 0xFF) / 255f, ((argb >> 24) & 0xFF) / 255f );
			}
			else if ( line.StartsWith( "SetGlyphBrush ", StringComparison.OrdinalIgnoreCase ) )
			{
				var parts = line.Split( ' ', StringSplitOptions.RemoveEmptyEntries );
				if ( parts.Length >= 3 && float.TryParse( parts[2], System.Globalization.CultureInfo.InvariantCulture, out var size ) )
					brush = MathF.Max( brush, size );
			}
			else if ( line.StartsWith( "DrawGlyphSmearOutline", StringComparison.OrdinalIgnoreCase ) && color is { } c )
				return new UiTextGlow( new Vector2( MathF.Max( brush * 0.5f, 2f ) ), c.WithAlphaMultiplied( 0.7f ), 100 );
		}
		return null;
	}

	UiFillStyle FillStyle( object value )
	{
		if ( Deref( value ) is not { } fill || !fill.Fields.ContainsKey( "BackgroundColor" ) ) return null;
		if ( _styles.TryGetValue( fill, out var cached ) ) return cached as UiFillStyle;
		var slice = Deref( fill["Slice9Fill"] );
		var result = new UiFillStyle
		{
			Name = fill.Get<string>( "Name" ),
			DrawBackground = fill.Get( "DrawBackground", false ),
			Background = ColorOf( fill.GetObject( "BackgroundColor" ) ) ?? Color.Transparent,
			BackgroundGradient = fill.Get( "UseBackgroundGradient", false ) ? Gradient( fill.GetObject( "BackgroundGradient" ) ) : null,
			DrawOutline = fill.Get( "DrawOutline", false ),
			Outline = ColorOf( fill.GetObject( "OutlineColor" ) ) ?? Color.Transparent,
			OutlineGradient = fill.Get( "UseOutlineGradient", false ) ? Gradient( fill.GetObject( "OutlineGradient" ) ) : null,
			TextureId = fill.Get<string>( "TextureId" ),
			Slice9 = slice is null ? null : new UiSlice9( slice.Get<string>( "TextureId" ), slice.Get( "MarginTop", 0 ), slice.Get( "MarginLeft", 0 ),
				slice.Get( "MarginRight", 0 ), slice.Get( "MarginBottom", 0 ), slice.Get( "Scale", 1f ), slice.Get( "TiledFill", false ), slice.Get( "FillCenter", true ) ),
		};
		_styles[fill] = result;
		return result;
	}

	UiButtonStyle ButtonStyle( EbxObject s )
	{
		if ( _styles.TryGetValue( s, out var cached ) ) return cached as UiButtonStyle;
		var result = new UiButtonStyle
		{
			Name = s.Get<string>( "Name" ),
			TextureId = s.Get<string>( "TextureId" ),
			Normal = FillStyle( s["FillDataNormal"] ),
			Hovered = FillStyle( s["FillDataHovered"] ),
			Pressed = FillStyle( s["FillDataPressed"] ),
			Disabled = FillStyle( s["FillDataDisabled"] ),
			NormalFont = FontStyle( s["NormalFontStyle"] ),
			HoveredFont = FontStyle( s["HoveredFontStyle"] ),
			PressedFont = FontStyle( s["PressedFontStyle"] ),
			DisabledFont = FontStyle( s["DisabledFontStyle"] ),
			NormalText = ColorOf( s.GetObject( "NormalTextColor" ) ) ?? Color.White,
			HoveredText = ColorOf( s.GetObject( "HoveredTextColor" ) ) ?? Color.White,
			PressedText = ColorOf( s.GetObject( "PressedTextColor" ) ) ?? Color.White,
			DisabledText = ColorOf( s.GetObject( "DisabledTextColor" ) ) ?? Color.White,
		};
		_styles[s] = result;
		return result;
	}

	// Lines a backdrop's data asks for by a prefix: so many to its height (UVWrap), how strong, how fast they scroll.
	static UiScanlines Scanlines( EbxObject data, string prefix )
	{
		float count = Number( data[prefix + "UVWrap"] ), alpha = Number( data[prefix + "Alpha"] );
		return count > 0 && alpha > 0 ? new UiScanlines( count, alpha, Number( data[prefix + "Speed"] ) ) : null;
	}

	static float Number( object value ) => value is float or double or int or uint or long or short or ushort or byte ? Convert.ToSingle( value ) : 0;

	Dictionary<string, UiTextureRegion> ReadTextureMappings()
	{
		var regions = new Dictionary<string, UiTextureRegion>( StringComparer.OrdinalIgnoreCase );
		foreach ( var name in Find( "UITextureMappingAsset" ) )
		{
			var root = Root( name );
			foreach ( var entry in root?.GetArray( "Output" ).Select( EbxObject.From ) ?? Enumerable.Empty<EbxObject>() )
			{
				// An entry names its texture by asset or resource, and its region as min and max or as one rect.
				if ( MappedId( entry ) is not { } id || TextureName( entry?["Texture"] ?? entry?["TextureRef"] ) is not { } file ) continue;
				var (min, max) = entry.GetObject( "UvRect" ) is { } rect
					? (new Vector2( rect.Get( "x", 0f ), rect.Get( "y", 0f ) ), new Vector2( rect.Get( "z", 1f ), rect.Get( "w", 1f ) ))
					: (Vec2( entry.GetObject( "Min" ), "x", "y" ), Vec2( entry.GetObject( "Max" ), "x", "y" ));
				regions.TryAdd( id, new UiTextureRegion( id, file, min, max ) );
			}
		}
		return regions;
	}

	// A port is named and answers to a query id.
	static bool IsPort( EbxObject o ) => o.Fields.ContainsKey( "Query" ) && o.Fields.ContainsKey( "InstanceName" );

	UiGraph ReadGraph( EbxObject root )
	{
		var graph = new UiGraph
		{
			Name = root.Get<string>( "Name" ),
			// A screen carries its own movie, or the path of one.
			IsScreen = root.Fields.ContainsKey( "UIAsset" ) || root.Fields.ContainsKey( "SwfPath" ),
			Modal = root.Get( "Modal", false ),
			Movie = NameOf( root["UIAsset"] ),
			Source = root,
		};
		var nodes = new Dictionary<EbxObject, UiNode>( ReferenceEqualityComparer.Instance );
		foreach ( var n in root.GetArray( "Nodes" ).Select( Deref ) )
		{
			if ( n is null ) continue;
			var node = new UiNode
			{
				Type = n.Type,
				Name = n.Get<string>( "Name" ),
				Asset = NameOf( n["WidgetAsset"] ) ?? NameOf( n["Screen"] ),
				InstanceName = n.Get<string>( "InstanceName" ),
				ZDepth = n.Get( "ZDepthLevel", 0 ),
				Source = n,
			};
			foreach ( var p in n.GetArray( "WidgetProperties" ).Select( Deref ) )
				if ( p?.Get<string>( "Name" ) is { Length: > 0 } key ) node.Properties[key] = p.Get<string>( "Value" );
			foreach ( var (field, value) in n.Fields )
			{
				if ( field is "Inputs" or "In" ) Ports( value, field, node.Inputs );
				else if ( field != "ParentGraph" ) Ports( value, field, node.Outputs );
			}
			nodes[n] = node;
			graph.Nodes.Add( node );
		}
		foreach ( var c in root.GetArray( "Connections" ).Select( Deref ) )
		{
			if ( c is null || Deref( c["SourceNode"] ) is not { } from || Deref( c["TargetNode"] ) is not { } to ) continue;
			if ( !nodes.TryGetValue( from, out var source ) || !nodes.TryGetValue( to, out var target ) ) continue;
			graph.Connections.Add( new UiConnection( source, PortName( c["SourcePort"], c.Get<string>( "SourcePortName" ) ), target,
				PortName( c["TargetPort"], c.Get<string>( "TargetPortName" ) ), c.Get( "NumScreensToPop", 0 ) ) );
		}
		return graph;
	}

	// A node's ports are lists (Inputs, Outputs) or single fields (In, Out, Show, True...) named for what they do.
	static void Ports( object value, string field, List<string> into )
	{
		if ( value is List<object> list )
		{
			foreach ( var item in list )
				if ( EbxObject.From( item ) is { } p && IsPort( p ) ) into.Add( p.Get<string>( "Name" ) is { Length: > 0 } n ? n : field );
		}
		else if ( EbxObject.From( value ) is { } port && IsPort( port ) )
			into.Add( port.Get<string>( "Name" ) is { Length: > 0 } n ? n : field );
	}

	static string PortName( object port, string fallback ) =>
		EbxObject.From( port )?.Get<string>( "Name" ) is { Length: > 0 } n ? n : fallback ?? "";

	// A pointer's target, read from the file it lives in where it's in another one.
	EbxObject Deref( object value )
	{
		if ( EbxObject.From( value ) is { } local ) return local;
		if ( value is not EbxPointer { External: { } import } || Partition( value ) is not { } p ) return null;
		return p.Objects.FirstOrDefault( o => o.InstanceGuid == import.ClassGuid ) ?? p.Root;
	}

	EbxPartition Partition( object value )
	{
		if ( value is not EbxPointer { External: { } import } ) return null;
		if ( _partitions.TryGetValue( import.FileGuid, out var cached ) ) return cached;
		EbxPartition partition = null;
		var name = ResolveFile( import.FileGuid );
		try { if ( name is not null ) partition = _db.GetPartition( name ); }
		catch ( Exception e ) { _db.Log?.Invoke( $"Couldn't read {name}: {e.Message}" ); }
		_partitions[import.FileGuid] = partition;
		return partition;
	}

	string NameOf( object value ) =>
		value is EbxPointer { External: { } import } ? ResolveFile( import.FileGuid ) : null;

	// UI assets reference each other and textures, which may lie outside the UI roots.
	string ResolveFile( Guid file ) => _db.ResolveFileGuid( file, _roots ) ?? _db.ResolveFileGuid( file, "" );

	static Vector2 Vec2( EbxObject o, string x, string y ) => o is null ? default : new Vector2( o.Get( x, 0f ), o.Get( y, 0f ) );

	static Vector3 Vec3( EbxObject o ) => o is null ? default : new Vector3( o.Get( "x", 0f ), o.Get( "y", 0f ), o.Get( "z", 0f ) );

	// UIElementColor: an rgb Vec3 and an alpha.
	static Color? ColorOf( EbxObject c )
	{
		if ( c?.GetObject( "Rgb" ) is not { } rgb ) return null;
		return new Color( rgb.Get( "x", 1f ), rgb.Get( "y", 1f ), rgb.Get( "z", 1f ), c.Get( "Alpha", 1f ) );
	}

	static Color[] Gradient( EbxObject g ) => g is null ? null : new[]
	{
		ColorOf( g.GetObject( "TopLeftColor" ) ) ?? Color.White,
		ColorOf( g.GetObject( "TopRightColor" ) ) ?? Color.White,
		ColorOf( g.GetObject( "BottomLeftColor" ) ) ?? Color.White,
		ColorOf( g.GetObject( "BottomRightColor" ) ) ?? Color.White,
	};
}
