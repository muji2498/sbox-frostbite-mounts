using System.Collections.Generic;
using Frostbite.Ebx;

namespace Frostbite.Ui;

/// <summary>
/// A widget built from UI elements (a UIWidgetBlueprint): layers of text, bitmaps, fills and nested widgets.
/// </summary>
public sealed class UiWidget
{
	public string Name { get; init; }
	/// <summary>The widget's data type: what game code drives it (UIGadgetInfoWidgetData, say).</summary>
	public string Kind { get; init; }
	public Vector2 Size { get; init; }
	public List<UiLayer> Layers { get; } = new();
	/// <summary>A backdrop drawn behind the dummies of its widgets that ask for it, grown by an expansion; null where it has none.</summary>
	public UiBackdrop Backdrop { get; init; }
	public EbxObject Source { get; init; }
}

public sealed record UiBackdrop( Color Color, string Shape, Vector2 Expand )
{
	/// <summary>Light lines across the backdrop: how many fit its height, how strong they are, and how fast they scroll in heights a second.</summary>
	public UiScanlines Scanlines { get; init; }
	/// <summary>Broader bands over the lines, alike.</summary>
	public UiScanlines Bands { get; init; }
}
public sealed record UiScanlines( float Count, float Alpha, float Speed );

public sealed class UiLayer
{
	public string Name { get; init; }
	public bool Visible { get; init; }
	public List<UiElement> Elements { get; } = new();
}

public enum UiElementKind
{
	Other,
	Text,
	Bitmap,
	Fill,
	Button,
	Statbar,
	/// <summary>An instance of another widget blueprint.</summary>
	Widget,
	/// <summary>A sized element that draws nothing of its own.</summary>
	Dummy,
	/// <summary>A vector shape: a rectangle, circle, line, polygon or arc drawn from its own fields.</summary>
	Shape,
	/// <summary>An SVG image: an icon, say. Often none is named, for the game to set as it runs.</summary>
	Image,
	Video,
	/// <summary>Holds elements of its own: stacks, padding, clipping...</summary>
	Container,
}

/// <summary>
/// One element of a layer. Layout values are the game's own: position and size in pixels of the widget's
/// design size, an anchor and offset that place it against its parent, and an expansion that says how a positioned
/// element follows its parent's size.
/// </summary>
public sealed record UiElement
{
	public UiElementKind Kind { get; init; }
	public string Type { get; init; }
	public string InstanceName { get; init; }
	public bool Visible { get; init; } = true;

	/// <summary>0 places the element by its anchor and offset; 1 by its position, against its parent's edges as <see cref="Expansion"/> says.</summary>
	public int LayoutMode { get; init; }
	/// <summary>The element's top left in its parent, as laid out at the sizes they were designed at.</summary>
	public Vector2 Position { get; init; }
	public Vector2 Size { get; init; }
	public Vector2 Anchor { get; init; }
	public Vector2 Offset { get; init; }
	/// <summary>
	/// How a positioned element follows its parent's size, per axis: z (across) and w (down) stretch it with its parent,
	/// keeping its margins to both edges; where an axis doesn't stretch, x (across) and y (down) are the share of the
	/// parent's growth it moves by, 0 keeping it by the top left, 1 by the bottom right.
	/// </summary>
	public Vector4 Expansion { get; init; }
	/// <summary>Euler degrees about the rotation pivot; z is the turn in the screen's plane.</summary>
	public Vector3 Rotation { get; init; }
	public Vector3 RotationPivot { get; init; }
	public float Z { get; init; }
	public Color Color { get; init; } = Color.White;
	/// <summary>The field of its widget's interface that gives the element its colour, over its own, where the widget is given one; 0 for none.</summary>
	public int ColorField { get; init; }
	/// <summary>The colours a placed widget's interface is given, by field; null for none.</summary>
	public IReadOnlyDictionary<int, UiColorFeed> GivenColors { get; init; }

	/// <summary>A text element's text: a localization id or literal text, and how it's laid out.</summary>
	public UiText Text { get; init; }
	public UiFontStyle FontStyle { get; init; }

	/// <summary>A bitmap's image: an id the texture mappings resolve, and the part of it shown.</summary>
	public string TextureId { get; init; }
	/// <summary>The texture the element names itself, where it doesn't go through a mapping.</summary>
	public string Texture { get; init; }
	/// <summary>Min x, min y, max x, max y of the mapped region shown, 0 to 1.</summary>
	public Vector4 UvRect { get; init; }
	public bool DistanceField { get; init; }
	/// <summary>A dummy that marks where its widget's backdrop is drawn.</summary>
	public bool DrawsBackdrop { get; init; }

	/// <summary>A fill's or button's look.</summary>
	public UiFillStyle Fill { get; init; }
	public UiButtonStyle ButtonStyle { get; init; }

	/// <summary>The blueprint a widget element instances.</summary>
	public string WidgetName { get; init; }

	/// <summary>A shape element's vector shape, rectangle or line.</summary>
	public UiShapeElement Shape { get; init; }

	/// <summary>An image element's SVG image asset.</summary>
	public string Image { get; init; }
	/// <summary>Clear space round the image, left, top, right and bottom, in the image's own pixels.</summary>
	public Vector4 ImagePadding { get; init; }

	/// <summary>A container's elements, laid out within it.</summary>
	public List<UiElement> Children { get; } = new();

	public EbxObject Source { get; init; }
}

public sealed class UiText
{
	/// <summary>Localization id, empty where the entries give the text.</summary>
	public string Sid { get; init; }
	/// <summary>The localization id's hash, where the element holds the hash rather than the id.</summary>
	public uint SidHash { get; init; }
	/// <summary>Literal text or localization ids, by whether they're localized.</summary>
	public List<(string Text, bool Localized)> Entries { get; } = new();
	public int HorizontalAlignment { get; init; }
	public int VerticalAlignment { get; init; }
	public bool Multiline { get; init; }
	public bool WordWrap { get; init; }
}

/// <summary>
/// A font style (UIElementFontStyle). Styles carry a definition per display; this is the HD one.
/// </summary>
public sealed class UiFontStyle
{
	public string Name { get; init; }
	public string Font { get; init; }
	public float Size { get; init; }
	public float LetterSpacing { get; init; }
	public int RowSpacing { get; init; }
	public Color Color { get; init; } = Color.White;
	public UiTextGlow Glow { get; init; }
	public UiTextShadow Shadow { get; init; }
}

public sealed record UiTextGlow( Vector2 Blur, Color Color, float Strength );
public sealed record UiTextShadow( Vector2 Blur, Color Color, float Strength, float Angle, float Distance );

/// <summary>
/// A fill's look (UIElementFillData): background and outline, each a flat colour or a four corner gradient,
/// and an optional nine slice texture.
/// </summary>
public sealed class UiFillStyle
{
	public string Name { get; init; }
	public bool DrawBackground { get; init; }
	public Color Background { get; init; }
	/// <summary>Top left, top right, bottom left, bottom right, where the background is a gradient.</summary>
	public Color[] BackgroundGradient { get; init; }
	public bool DrawOutline { get; init; }
	public Color Outline { get; init; }
	public Color[] OutlineGradient { get; init; }
	public string TextureId { get; init; }
	public UiSlice9 Slice9 { get; init; }
}

public sealed record UiSlice9( string TextureId, int Top, int Left, int Right, int Bottom, float Scale, bool Tiled, bool FillCenter );

public sealed class UiButtonStyle
{
	public string Name { get; init; }
	public string TextureId { get; init; }
	public UiFillStyle Normal { get; init; }
	public UiFillStyle Hovered { get; init; }
	public UiFillStyle Pressed { get; init; }
	public UiFillStyle Disabled { get; init; }
	public UiFontStyle NormalFont { get; init; }
	public UiFontStyle HoveredFont { get; init; }
	public UiFontStyle PressedFont { get; init; }
	public UiFontStyle DisabledFont { get; init; }
	public Color NormalText { get; init; }
	public Color HoveredText { get; init; }
	public Color PressedText { get; init; }
	public Color DisabledText { get; init; }
}

/// <summary>
/// Where a texture id points: a texture and the part of it the id names, 0 to 1.
/// </summary>
public sealed record UiTextureRegion( string Id, string Texture, Vector2 Min, Vector2 Max );

/// <summary>
/// A UI flow graph (UIGraphAsset) or screen (UIScreenAsset): nodes wired port to port.
/// A screen's widget nodes place Scaleform widgets on it, and the screen may carry a movie of its own.
/// </summary>
public sealed class UiGraph
{
	public string Name { get; init; }
	public bool IsScreen { get; init; }
	public bool Modal { get; init; }
	/// <summary>A screen's own Scaleform movie asset (a UIAsset), if it has one.</summary>
	public string Movie { get; init; }
	public List<UiNode> Nodes { get; } = new();
	public List<UiConnection> Connections { get; } = new();
	public EbxObject Source { get; init; }
}

public sealed class UiNode
{
	/// <summary>The node's type: WidgetNode, StateNode, ActionNode, DataSetNode...</summary>
	public string Type { get; init; }
	public string Name { get; init; }
	/// <summary>A widget node's widget asset (a UIWidgetAsset), or a state or dialog node's screen.</summary>
	public string Asset { get; init; }
	public string InstanceName { get; init; }
	public int ZDepth { get; init; }
	public Dictionary<string, string> Properties { get; } = new();
	public List<string> Inputs { get; } = new();
	public List<string> Outputs { get; } = new();
	public EbxObject Source { get; init; }
}

public sealed record UiConnection( UiNode From, string FromPort, UiNode To, string ToPort, int ScreensToPop );

/// <summary>
/// A Scaleform movie (a UIAsset's or UIWidgetAsset's SwfMovieResource). Movies are "CFX": a GFx movie
/// whose body after the eight byte header is zlib compressed; "GFX" movies aren't.
/// </summary>
public sealed class UiMovie
{
	public string Name { get; init; }
	public byte Version { get; init; }
	public bool Compressed { get; init; }
	/// <summary>The whole movie's size once inflated, header included.</summary>
	public int Length { get; init; }
	public byte[] Data { get; init; }
	/// <summary>Events the movie raises or answers to, by query id.</summary>
	public List<(string Name, int Query, bool IsOutput)> Events { get; } = new();
}

/// <summary>
/// A font drawn from glyph outlines, as a Scaleform movie defines it. Lengths are in font units: an em is <see cref="Units"/> wide.
/// </summary>
public sealed class UiFont
{
	public string Name { get; init; }
	public bool Bold { get; init; }
	public bool Italic { get; init; }
	public float Units { get; init; } = 1024;
	public float Ascent { get; init; }
	public float Descent { get; init; }
	public float Leading { get; init; }
	public Dictionary<char, UiGlyph> Glyphs { get; } = new();
	public Dictionary<(char, char), float> Kerning { get; } = new();
}

/// <summary>A glyph's outline, y down from the baseline, and how far it moves the pen.</summary>
public sealed class UiGlyph
{
	public char Code { get; init; }
	public float Advance { get; init; }
	public List<UiPathSegment> Outline { get; } = new();
}

/// <summary>One step of an outline: a move, a line, or a quadratic curve bent toward <see cref="Control"/>.</summary>
public readonly record struct UiPathSegment( UiPathKind Kind, Vector2 Control, Vector2 To );

public enum UiPathKind { Move, Line, Curve }
