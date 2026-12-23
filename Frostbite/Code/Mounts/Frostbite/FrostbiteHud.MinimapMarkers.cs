using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ui;
using Sandbox.UI;

namespace FrostbiteMounts;

/// <summary>
/// A combat area's outline on the ground (world space), the team it keeps in (1 or 2, or 0 for both) and the stage of the
/// match it's for, from 0; -1 for all of it.
/// </summary>
public sealed class FrostbiteMinimapArea
{
	public int Team { get; set; }
	public int Stage { get; set; } = -1;
	public List<Vector3> Points { get; set; } = new();
}

/// <summary>
/// An objective on the map: where, its letter, the team it belongs to (0 for none), the stage of the match it's for, from
/// 0 (-1 for all of it), and its icons from the icon sheet: no one's, the local team's and the other's.
/// </summary>
public sealed class FrostbiteMinimapMarker
{
	public Vector3 Position { get; set; }
	public string Label { get; set; }
	public int Team { get; set; }
	public int Stage { get; set; } = -1;
	public List<string> Icons { get; set; } = new();
}

public sealed partial class FrostbiteHud
{
	/// <summary>Multiplies the map's picture.</summary>
	[Property, Group( "Minimap Markers" )] public Color MinimapTint { get; set; } = Color.White;

	/// <summary>
	/// The combat areas of the mode played. The local player's team's (and those for both teams) are drawn: what's
	/// outside them all is striped, and their edges are lined.
	/// </summary>
	[Property, Group( "Minimap Markers" )] public List<FrostbiteMinimapArea> MinimapAreas { get; set; } = new();

	/// <summary>The mode's objectives, besides its capture points; drawn at the flags' size and in their font.</summary>
	[Property, Group( "Minimap Markers" )] public List<FrostbiteMinimapMarker> MinimapMarkers { get; set; } = new();

	/// <summary>The stages the match goes through: only its current one's areas and objectives are drawn. None where it has no stages.</summary>
	[Property, Group( "Minimap Markers" )] public FrostbiteStageMenu MinimapStages { get; set; }

	/// <summary>
	/// Outside the combat area, stripes of these two colours, as wide together as the pattern, softened at their edges;
	/// widths in design pixels. Both clear, and no edge, draws nothing.
	/// </summary>
	[Property, Group( "Minimap Markers" )] public Color MinimapOutsideColor { get; set; } = Color.Transparent;
	[Property, Group( "Minimap Markers" )] public Color MinimapOutsideStripeColor { get; set; } = Color.Transparent;
	[Property, Group( "Minimap Markers" )] public float MinimapOutsidePattern { get; set; } = 14;
	[Property, Group( "Minimap Markers" )] public float MinimapOutsideSoftness { get; set; } = 1;

	/// <summary>The combat area's edge; 0 wide draws none.</summary>
	[Property, Group( "Minimap Markers" )] public Color MinimapEdgeColor { get; set; } = Color.Transparent;
	[Property, Group( "Minimap Markers" )] public float MinimapEdgeWidth { get; set; }

	/// <summary>
	/// Capture points' icons from the icon sheet, unheld, held by the local player's team and held by the other: none
	/// set draws no flags. Each is drawn this many design pixels across, with the point's letter in its middle.
	/// </summary>
	[Property, Group( "Minimap Markers" )] public List<string> MinimapFlagIcons { get; set; } = new();
	[Property, Group( "Minimap Markers" )] public float MinimapFlagSize { get; set; } = 26;
	[Property, Group( "Minimap Markers" )] public string MinimapFlagFont { get; set; }
	[Property, Group( "Minimap Markers" )] public float MinimapFlagLetterSize { get; set; } = 11;
	[Property, Group( "Minimap Markers" )] public Color MinimapFlagLetterColor { get; set; } = Color.White;

	/// <summary>The colours of unheld points, the local team's and the other's, as their areas are filled.</summary>
	[Property, Group( "Minimap Markers" )] public List<Color> MinimapTeamColors { get; set; } = new() { Color.White, new( 0, 0.6f, 1 ), new( 1, 0.35f, 0 ) };

	/// <summary>How opaque a capture point's area is drawn; 0 draws none.</summary>
	[Property, Group( "Minimap Markers" ), Range( 0, 1 )] public float MinimapCaptureAreaAlpha { get; set; }

	/// <summary>Blinks a second a point's icon flashes while its flag is moving; 0 doesn't.</summary>
	[Property, Group( "Minimap Markers" )] public float MinimapCaptureBlinkRate { get; set; }
}

public sealed partial class FrostbiteHudPanel
{
	sealed class MinimapFlag
	{
		public FrostbiteCapturePoint Point;
		public Vector3 At;
		public Panel Holder, Area;
		public Panel[] Icons;
		public float LastControl, Moved = float.NegativeInfinity;
	}

	sealed class MinimapObjective
	{
		public FrostbiteMinimapMarker Marker;
		public Panel Holder;
		public Panel[] Icons;
	}

	Panel _outside, _flagLayer;
	readonly List<MinimapObjective> _objectives = new();
	readonly List<MinimapFlag> _flags = new();
	// Drawing outside the combat area takes a while, so it's kept for each team and stage while the HUD is rebuilt at the same size.
	readonly Dictionary<(int Team, int Stage), Texture> _outsideTextures = new();
	(int Team, int Stage)? _outsideShown;
	Vector2 _overlaySize;

	// The pixels drawn outside the combat area, and each capture point's area under it, move and turn with the map; the
	// flags' icons sit in a layer above that stays upright, placed where their points land every frame.
	void BuildMarkers( UiLibrary ui, Panel clip, float perUnit )
	{
		_flags.Clear();
		_objectives.Clear();
		_outsideShown = null;
		_outside = null;
		_flagLayer = null;

		// The overlays are drawn as finely as the map shows on screen, as far as a texture allows.
		var mapSize = Hud.MinimapExtent * 2 * perUnit * MathF.Max( Screen.Height / Hud.DesignHeight, 1 );
		float fit = MathF.Min( 1, 2048 / MathF.Max( mapSize.x, mapSize.y ) );
		var overlaySize = new Vector2( MathF.Max( 1, MathF.Ceiling( mapSize.x * fit ) ), MathF.Max( 1, MathF.Ceiling( mapSize.y * fit ) ) );
		if ( overlaySize != _overlaySize ) _outsideTextures.Clear();
		_overlaySize = overlaySize;

		var points = Scene.GetAllComponents<FrostbiteCapturePoint>().OrderBy( p => p.Label ).ToList();
		if ( Hud.MinimapCaptureAreaAlpha > 0 )
			foreach ( var point in points )
				if ( CaptureArea( point ) is { } area ) _flags.Add( new MinimapFlag { Point = point, Area = area } );

		bool drawsOutside = Hud.MinimapOutsideColor.a > 0 || Hud.MinimapOutsideStripeColor.a > 0 || Hud.MinimapEdgeWidth > 0 && Hud.MinimapEdgeColor.a > 0;
		if ( Hud.MinimapAreas.Count > 0 && drawsOutside )
		{
			_outside = Box( _map, Vector2.Zero, Vector2.Zero );
			_outside.Style.Width = Length.Percent( 100 );
			_outside.Style.Height = Length.Percent( 100 );
			_outside.Style.BackgroundSizeX = Length.Percent( 100 );
			_outside.Style.BackgroundSizeY = Length.Percent( 100 );
			_outside.Style.BackgroundRepeat = BackgroundRepeat.NoRepeat;
		}

		var icons = Hud.MinimapFlagIcons.Count > 0 && !string.IsNullOrEmpty( Hud.MinimapIcons ) ? ui.Icons( Hud.MinimapIcons, Hud.MinimapIconSheet ?? "" ) : null;
		var markerIcons = Hud.MinimapMarkers.Count > 0 && !string.IsNullOrEmpty( Hud.MinimapIcons ) ? ui.Icons( Hud.MinimapIcons, Hud.MinimapIconSheet ?? "" ) : null;
		if ( (icons is null || points.Count == 0) && markerIcons is null ) return;
		_flagLayer = Box( clip, Vector2.Zero, _mapView );
		(Panel Holder, Panel[] Icons) Icon( List<string> names, string label )
		{
			var size = new Vector2( Hud.MinimapFlagSize, Hud.MinimapFlagSize );
			var holder = Box( _flagLayer, Vector2.Zero, size );
			var drawn = names.Select( name => (icons ?? markerIcons).TryGetValue( name ?? "", out var icon ) ? _builder.Icon( holder, icon, size, Color.White ) : null ).ToArray();
			var letter = _builder.MakeText( Hud.MinimapFlagFont, Hud.MinimapFlagLetterSize, Hud.MinimapFlagLetterColor, size );
			letter.Text = label ?? "";
			holder.AddChild( letter );
			return (holder, drawn);
		}

		foreach ( var marker in Hud.MinimapMarkers )
		{
			var (holder, drawn) = Icon( marker.Icons, marker.Label );
			_objectives.Add( new MinimapObjective { Marker = marker, Holder = holder, Icons = drawn } );
		}
		if ( icons is null ) return;
		foreach ( var point in points )
		{
			var flag = _flags.FirstOrDefault( f => f.Point == point );
			if ( flag is null ) _flags.Add( flag = new MinimapFlag { Point = point } );
			flag.At = point.WorldPosition;
			flag.LastControl = point.Control;
			(flag.Holder, flag.Icons) = Icon( Hud.MinimapFlagIcons, point.Label );
		}
	}

	void UpdateMarkers( Vector2 at, float perUnit, float turn )
	{
		int team = LocalTeam();
		int stage = Hud.MinimapStages.IsValid() ? Hud.MinimapStages.Current : -1;
		if ( _outside is not null && _outside.IsValid() && (team, stage) != _outsideShown )
		{
			_outsideShown = (team, stage);
			if ( !_outsideTextures.TryGetValue( (team, stage), out var texture ) ) _outsideTextures[(team, stage)] = texture = OutsideTexture( team, stage );
			_outside.Style.BackgroundImage = texture;
		}

		var middle = _mapView * 0.5f;
		float radians = turn * MathF.PI / 180, cos = MathF.Cos( radians ), sin = MathF.Sin( radians );
		// Puts an icon where a place is on the map, turned with it about the middle of the view, showing one of its looks.
		void Place( Panel holder, Panel[] icons, Vector3 world, int shown )
		{
			var offset = MapPixel( world, perUnit ) - at;
			var turned = new Vector2( offset.x * cos - offset.y * sin, offset.x * sin + offset.y * cos );
			holder.Style.Left = Length.Pixels( middle.x + turned.x - Hud.MinimapFlagSize * 0.5f );
			holder.Style.Top = Length.Pixels( middle.y + turned.y - Hud.MinimapFlagSize * 0.5f );
			for ( int i = 0; i < icons.Length; i++ )
				if ( icons[i] is { } icon ) icon.Style.Display = i == Math.Min( shown, icons.Length - 1 ) ? DisplayMode.Flex : DisplayMode.None;
		}

		foreach ( var objective in _objectives )
		{
			if ( !objective.Holder.IsValid() ) continue;
			var marker = objective.Marker;
			bool on = InStage( marker.Stage, stage );
			objective.Holder.Style.Display = on ? DisplayMode.Flex : DisplayMode.None;
			if ( on ) Place( objective.Holder, objective.Icons, marker.Position, marker.Team == 0 ? 0 : marker.Team == team ? 1 : 2 );
		}

		foreach ( var flag in _flags )
		{
			if ( !flag.Point.IsValid() ) continue;
			int shown = flag.Point.Owner == 0 ? 0 : flag.Point.Owner == team ? 1 : 2;
			if ( flag.Point.Control != flag.LastControl ) flag.Moved = Time.Now;
			flag.LastControl = flag.Point.Control;
			float blink = Hud.MinimapCaptureBlinkRate > 0 && Time.Now - flag.Moved < 0.5f ? 0.6f + 0.4f * MathF.Cos( Time.Now * Hud.MinimapCaptureBlinkRate * MathF.Tau ) : 1;

			if ( flag.Area is not null && flag.Area.IsValid() )
			{
				flag.Area.Style.BackgroundTint = TeamColor( shown ).WithAlpha( 1 );
				flag.Area.Style.Opacity = Hud.MinimapCaptureAreaAlpha * TeamColor( shown ).a * blink;
			}
			if ( flag.Holder is null || !flag.Holder.IsValid() ) continue;
			Place( flag.Holder, flag.Icons, flag.At, shown );
			flag.Holder.Style.Opacity = blink;
		}
	}

	// Whether something for one stage, or for all (-1), shows at the match's stage, or with every stage shown (-1).
	static bool InStage( int stage, int current ) => stage < 0 || current < 0 || stage == current;

	Color TeamColor( int shown ) => shown < Hud.MinimapTeamColors.Count ? Hud.MinimapTeamColors[shown] : Color.White;

	// The team the local player plays for, as the game mode says; with no game mode sorting players, the first.
	int LocalTeam()
	{
		if ( FrostbiteCapturePoint.TeamOf is not { } teamOf ) return 1;
		var player = Scene.GetAllComponents<PlayerController>().FirstOrDefault( p => !p.IsProxy );
		return player is not null && teamOf( player.GameObject ) is var team and (1 or 2) ? team : 1;
	}

	// A world position in the map picture's pixels, before it's moved and turned under the view.
	Vector2 MapPixel( Vector3 world, float perUnit )
	{
		var offset = world - Hud.MinimapCenter;
		return new Vector2( Vector3.Dot( offset, Hud.MinimapRight ), Vector3.Dot( offset, Hud.MinimapDown ) ) * perUnit + Hud.MinimapExtent * 2 * perUnit * 0.5f;
	}

	// A world position in the overlays' texels.
	Vector2 OverlayTexel( Vector3 world )
	{
		var offset = world - Hud.MinimapCenter;
		var share = new Vector2( Vector3.Dot( offset, Hud.MinimapRight ) / (Hud.MinimapExtent.x * 2), Vector3.Dot( offset, Hud.MinimapDown ) / (Hud.MinimapExtent.y * 2) );
		return (share + 0.5f) * _overlaySize;
	}

	// Stripes outside the team's combat areas at a stage and a line along their edges. Where the mode gives the team none of its own, every area counts.
	Texture OutsideTexture( int team, int stage )
	{
		var played = Hud.MinimapAreas.Where( a => InStage( a.Stage, stage ) ).ToList();
		var areas = played.Where( a => a.Team == 0 || a.Team == team ).ToList();
		if ( areas.Count == 0 ) areas = played;
		var outlines = areas.Where( a => a.Points.Count >= 3 ).Select( a => a.Points.Select( OverlayTexel ).ToArray() ).ToList();
		int w = (int)_overlaySize.x, h = (int)_overlaySize.y;
		float texelsPerPixel = _overlaySize.x / (Hud.MinimapExtent.x * 2 * _mapView.x / Hud.MinimapViewWidth);
		var pixels = MinimapRaster.Outside( outlines, w, h, Hud.MinimapOutsideColor, Hud.MinimapOutsideStripeColor,
			Hud.MinimapOutsidePattern * texelsPerPixel, Hud.MinimapOutsideSoftness * texelsPerPixel, Hud.MinimapEdgeColor, Hud.MinimapEdgeWidth * texelsPerPixel );
		return Texture.Create( w, h ).WithName( $"{Hud.MinimapTexture}_outside_{team}_{stage}" ).WithData( pixels ).WithMips().Finish();
	}

	// A capture point's area as a white shape over the part of the map it covers, tinted as the point changes hands.
	Panel CaptureArea( FrostbiteCapturePoint point )
	{
		var outline = point.Area.Count >= 3 ? point.Area.Select( OverlayTexel ).ToArray()
			: Enumerable.Range( 0, 48 ).Select( i => OverlayTexel( point.WorldPosition + new Vector3( MathF.Cos( i * MathF.Tau / 48 ), MathF.Sin( i * MathF.Tau / 48 ), 0 ) * point.Radius ) ).ToArray();
		var min = new Vector2( MathF.Floor( outline.Min( p => p.x ) ) - 1, MathF.Floor( outline.Min( p => p.y ) ) - 1 );
		var max = new Vector2( MathF.Ceiling( outline.Max( p => p.x ) ) + 1, MathF.Ceiling( outline.Max( p => p.y ) ) + 1 );
		int w = (int)(max.x - min.x), h = (int)(max.y - min.y);
		if ( w < 2 || h < 2 || w > 2048 || h > 2048 ) return null;
		var pixels = MinimapRaster.Shape( outline.Select( p => p - min ).ToArray(), w, h );
		var panel = Box( _map, Vector2.Zero, Vector2.Zero );
		panel.Style.Left = Length.Percent( min.x / _overlaySize.x * 100 );
		panel.Style.Top = Length.Percent( min.y / _overlaySize.y * 100 );
		panel.Style.Width = Length.Percent( w / _overlaySize.x * 100 );
		panel.Style.Height = Length.Percent( h / _overlaySize.y * 100 );
		panel.Style.BackgroundImage = Texture.Create( w, h ).WithName( $"{Hud.MinimapTexture}_capture_{point.Label}" ).WithData( pixels ).WithMips().Finish();
		panel.Style.BackgroundSizeX = Length.Percent( 100 );
		panel.Style.BackgroundSizeY = Length.Percent( 100 );
		panel.Style.BackgroundRepeat = BackgroundRepeat.NoRepeat;
		return panel;
	}
}

/// <summary>Draws the minimap's overlays into RGBA pixels: filled outlines a row at a time, and lines by their distance.</summary>
static class MinimapRaster
{
	/// <summary>
	/// Diagonal stripes of two colours outside every outline, period texels wide together, and the edge of them all together lined.
	/// </summary>
	public static byte[] Outside( List<Vector2[]> outlines, int w, int h, Color stripe, Color between, float period, float softness, Color edge, float edgeWidth )
	{
		var inside = Inside( outlines, w, h, 1 );
		var line = new float[w * h];
		if ( edgeWidth > 0 && edge.a > 0 )
			foreach ( var outline in outlines )
				for ( int i = 0; i < outline.Length; i++ )
					Segment( line, w, h, outline[i], outline[(i + 1) % outline.Length], edgeWidth * 0.5f );
		if ( outlines.Count > 1 ) KeepOuter( line, inside, w, h, (int)MathF.Ceiling( edgeWidth * 0.5f + 1 ) );

		var pixels = new byte[w * h * 4];
		period = MathF.Max( period, 2 );
		softness = MathF.Max( softness, 0.5f );
		for ( int y = 0; y < h; y++ )
			for ( int x = 0; x < w; x++ )
			{
				int i = y * w + x;
				var fill = Color.Transparent;
				if ( inside[i] < 1 )
				{
					// Along the stripes' normal, the first half of each period is one colour and the second the other.
					float u = ((x + y + 1) * 0.70710678f) % period, half = period * 0.5f;
					float toEdge = MathF.Min( MathF.Min( u, MathF.Abs( u - half ) ), period - u );
					float own = Math.Clamp( 0.5f + toEdge / softness, 0, 1 );
					fill = u < half ? Color.Lerp( between, stripe, own ) : Color.Lerp( stripe, between, own );
					fill = fill.WithAlpha( fill.a * (1 - inside[i]) );
				}
				var c = Over( edge.WithAlpha( edge.a * line[i] ), fill );
				pixels[i * 4] = Byte( c.r );
				pixels[i * 4 + 1] = Byte( c.g );
				pixels[i * 4 + 2] = Byte( c.b );
				pixels[i * 4 + 3] = Byte( c.a );
			}
		return pixels;
	}

	// Clears lines with nothing outside within reach: where outlines overlap, only the edge of them all together is lined.
	static void KeepOuter( float[] line, float[] inside, int w, int h, int reach )
	{
		bool NearOutside( int x, int y )
		{
			for ( int ny = Math.Max( 0, y - reach ); ny <= Math.Min( h - 1, y + reach ); ny++ )
				for ( int nx = Math.Max( 0, x - reach ); nx <= Math.Min( w - 1, x + reach ); nx++ )
					if ( inside[ny * w + nx] < 0.5f ) return true;
			return false;
		}

		for ( int y = 0; y < h; y++ )
			for ( int x = 0; x < w; x++ )
				if ( line[y * w + x] > 0 && !NearOutside( x, y ) ) line[y * w + x] = 0;
	}

	/// <summary>An outline filled white, its edges smoothed.</summary>
	public static byte[] Shape( Vector2[] outline, int w, int h )
	{
		var cover = Inside( new List<Vector2[]> { outline }, w, h, 4 );
		var pixels = new byte[w * h * 4];
		for ( int i = 0; i < cover.Length; i++ )
		{
			pixels[i * 4] = pixels[i * 4 + 1] = pixels[i * 4 + 2] = 255;
			pixels[i * 4 + 3] = Byte( cover[i] );
		}
		return pixels;
	}

	// How much of each texel is inside any of the outlines (each even-odd), from rows sampled that many times per texel
	// and their spans' ends counted to a fraction.
	static float[] Inside( List<Vector2[]> outlines, int w, int h, int samples )
	{
		var cover = new float[w * h];
		var row = new float[w];
		var amount = new float[w];
		var crossings = new List<float>();
		float share = 1f / samples;
		for ( int y = 0; y < h; y++ )
		{
			Array.Clear( row );
			for ( int s = 0; s < samples; s++ )
			{
				float py = y + (s + 0.5f) * share;
				Array.Clear( amount );
				foreach ( var outline in outlines )
				{
					crossings.Clear();
					for ( int i = 0, j = outline.Length - 1; i < outline.Length; j = i++ )
					{
						var a = outline[i];
						var b = outline[j];
						if ( (a.y > py) != (b.y > py) ) crossings.Add( a.x + (py - a.y) * (b.x - a.x) / (b.y - a.y) );
					}
					crossings.Sort();
					for ( int k = 0; k + 1 < crossings.Count; k += 2 )
						AddSpan( amount, crossings[k], crossings[k + 1] );
				}
				for ( int x = 0; x < w; x++ ) row[x] += MathF.Min( amount[x], 1 ) * share;
			}
			Array.Copy( row, 0, cover, y * w, w );
		}
		return cover;
	}

	// Adds how much of each texel a span along a row covers.
	static void AddSpan( float[] amount, float from, float to )
	{
		int w = amount.Length;
		from = Math.Clamp( from, 0, w );
		to = Math.Clamp( to, 0, w );
		if ( to <= from ) return;
		int first = (int)from, last = Math.Min( (int)MathF.Ceiling( to ) - 1, w - 1 );
		for ( int x = first; x <= last; x++ )
			amount[x] += MathF.Min( to, x + 1 ) - MathF.Max( from, x );
	}

	// A line from a to b, radius texels each side, kept as the most each texel is covered by any line.
	static void Segment( float[] cover, int w, int h, Vector2 a, Vector2 b, float radius )
	{
		var d = b - a;
		float length = d.Length;
		float reach = radius + 1;
		int top = Math.Max( 0, (int)MathF.Floor( MathF.Min( a.y, b.y ) - reach ) ), bottom = Math.Min( h - 1, (int)MathF.Ceiling( MathF.Max( a.y, b.y ) + reach ) );
		float left = MathF.Min( a.x, b.x ) - reach, right = MathF.Max( a.x, b.x ) + reach;
		for ( int y = top; y <= bottom; y++ )
		{
			float py = y + 0.5f, from = left, to = right;
			// Across a row, only near where the line crosses it.
			if ( MathF.Abs( d.y ) > 1e-3f )
			{
				float x = a.x + (py - a.y) * d.x / d.y, spread = reach * length / MathF.Abs( d.y );
				from = MathF.Max( from, x - spread );
				to = MathF.Min( to, x + spread );
			}
			for ( int x = Math.Max( 0, (int)MathF.Floor( from ) ); x <= Math.Min( w - 1, (int)MathF.Ceiling( to ) ); x++ )
			{
				var p = new Vector2( x + 0.5f, py );
				float t = length > 0 ? Math.Clamp( Vector2.Dot( p - a, d ) / (length * length), 0, 1 ) : 0;
				float covered = Math.Clamp( radius + 0.5f - (p - (a + d * t)).Length, 0, 1 );
				int i = y * w + x;
				if ( covered > cover[i] ) cover[i] = covered;
			}
		}
	}

	// One colour over another, neither premultiplied.
	static Color Over( Color top, Color under )
	{
		float a = top.a + under.a * (1 - top.a);
		if ( a <= 0 ) return Color.Transparent;
		return new Color( (top.r * top.a + under.r * under.a * (1 - top.a)) / a, (top.g * top.a + under.g * under.a * (1 - top.a)) / a,
			(top.b * top.a + under.b * under.a * (1 - top.a)) / a, a );
	}

	static byte Byte( float value ) => (byte)Math.Clamp( value * 255 + 0.5f, 0, 255 );
}
