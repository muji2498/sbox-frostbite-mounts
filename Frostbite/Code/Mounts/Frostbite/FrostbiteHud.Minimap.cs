using System;
using System.Collections.Generic;
using System.Globalization;
using Frostbite.Ui;
using Sandbox.UI;

namespace FrostbiteMounts;

public sealed partial class FrostbiteHud
{
	/// <summary>The element, by instance name, the minimap is drawn in; empty draws none.</summary>
	[Property, Group( "Minimap" )] public string Minimap { get; set; }

	/// <summary>The picture of the level from above, and the world box it covers: its middle and half its size along the picture's right and down.</summary>
	[Property, Group( "Minimap" )] public string MinimapTexture { get; set; }
	[Property, Group( "Minimap" )] public Vector3 MinimapCenter { get; set; }
	[Property, Group( "Minimap" )] public Vector2 MinimapExtent { get; set; }
	[Property, Group( "Minimap" )] public Vector3 MinimapRight { get; set; } = Vector3.Forward;
	[Property, Group( "Minimap" )] public Vector3 MinimapDown { get; set; } = Vector3.Right;

	/// <summary>Degrees clockwise from the picture's up to north.</summary>
	[Property, Group( "Minimap" )] public float MinimapNorth { get; set; }

	/// <summary>How much of the world, in world units, the minimap shows across.</summary>
	[Property, Group( "Minimap" )] public float MinimapViewWidth { get; set; } = 100 * FrostbiteModelLoader.Scale;

	[Property, Group( "Minimap" ), Range( 0, 1 )] public float MinimapOpacity { get; set; } = 1;

	/// <summary>The player's icon: a movie, its icon sheet and the icon's label.</summary>
	[Property, Group( "Minimap" )] public string MinimapIcons { get; set; }
	[Property, Group( "Minimap" )] public string MinimapIconSheet { get; set; }
	[Property, Group( "Minimap" )] public string MinimapPlayerIcon { get; set; }

	/// <summary>Compass letters spaced evenly round the edge, clockwise from north, in a game font by alias.</summary>
	[Property, Group( "Minimap" )] public List<string> MinimapCompass { get; set; } = new();
	[Property, Group( "Minimap" )] public string MinimapCompassFont { get; set; }
	[Property, Group( "Minimap" )] public float MinimapCompassSize { get; set; } = 14;
	[Property, Group( "Minimap" )] public Color MinimapCompassColor { get; set; } = Color.White;

	/// <summary>
	/// Host HUD panels, by type name, whose bottom-left box the minimap is lifted above while they show: the sandbox's
	/// health. The box is <see cref="ClearOfHeight"/> pixels tall on a 1080 high screen, above a margin of
	/// <see cref="ClearOfMargin"/> percent of the screen's width.
	/// </summary>
	[Property, Group( "Minimap" )] public List<string> ClearOfPanels { get; set; } = new() { "Vitals" };
	[Property, Group( "Minimap" )] public float ClearOfHeight { get; set; } = 102;
	[Property, Group( "Minimap" )] public float ClearOfMargin { get; set; } = 2;
}

public sealed partial class FrostbiteHudPanel
{
	Panel _map, _pivot, _minimapHost, _lifted;
	float _liftedTop, _lift, _turn;
	Vector2 _mapView;
	readonly List<Panel> _compass = new();

	void BuildMinimap( FrostbiteGameMount mount, UiLibrary ui )
	{
		_map = null;
		_compass.Clear();
		if ( string.IsNullOrEmpty( Hud.Minimap ) || !_builder.Named.TryGetValue( Hud.Minimap, out var host ) ) return;
		if ( string.IsNullOrEmpty( Hud.MinimapTexture ) || mount.LoadTexture( Hud.MinimapTexture ) is not { } texture ) return;
		_mapView = new Vector2( host.Style.Width?.Value ?? 0, host.Style.Height?.Value ?? 0 );
		if ( _mapView.x <= 0 || _mapView.y <= 0 ) return;

		// The widget holding the minimap is what's lifted clear of the host's HUD: the outermost panel short of the screen.
		_minimapHost = host;
		_lifted = host;
		for ( var p = host.Parent; p is not null && p != Panel && p.Style.Width?.Unit == LengthUnit.Pixels && p.Style.Width.Value.Value < _built.x * 0.9f; p = p.Parent ) _lifted = p;
		_liftedTop = _lifted.Style.Top?.Value ?? 0;
		_lift = 0;

		var clip = Box( host, Vector2.Zero, _mapView );
		clip.Style.Overflow = OverflowMode.Hidden;
		// The map hangs in a box the size of the view, which turns about its middle: the camera's spot is put there.
		_pivot = Box( clip, Vector2.Zero, _mapView );
		_map = Box( _pivot, Vector2.Zero, _mapView );
		_map.Style.BackgroundImage = texture;
		_map.Style.BackgroundSizeX = Length.Percent( 100 );
		_map.Style.BackgroundSizeY = Length.Percent( 100 );
		_map.Style.BackgroundRepeat = BackgroundRepeat.NoRepeat;
		_map.Style.Opacity = Hud.MinimapOpacity;
		_map.Style.BackgroundTint = Hud.MinimapTint;
		BuildMarkers( ui, clip, _mapView.x / Hud.MinimapViewWidth );

		foreach ( var letter in Hud.MinimapCompass )
		{
			var field = new Vector2( Hud.MinimapCompassSize * 2, Hud.MinimapCompassSize * 1.5f );
			var holder = Box( clip, Vector2.Zero, field );
			var text = _builder.MakeText( Hud.MinimapCompassFont, Hud.MinimapCompassSize, Hud.MinimapCompassColor, field );
			text.Text = letter;
			holder.AddChild( text );
			_compass.Add( holder );
		}

		// The player stays in the middle, facing up: the map turns beneath them.
		if ( !string.IsNullOrEmpty( Hud.MinimapIcons ) && ui.Icons( Hud.MinimapIcons, Hud.MinimapIconSheet ?? "" ).TryGetValue( Hud.MinimapPlayerIcon ?? "", out var icon )
			&& _builder.Icon( clip, icon, icon.Size, Color.White ) is { } player )
		{
			player.Style.Left = Length.Pixels( _mapView.x * 0.5f - icon.Origin.x );
			player.Style.Top = Length.Pixels( _mapView.y * 0.5f - icon.Origin.y );
		}
	}

	// Heading up: the picture is placed so the camera's spot sits in the middle and turned so its facing points up.
	void UpdateMinimap()
	{
		if ( _map is null || !_map.IsValid() || Scene.Camera is not { } camera || Hud.MinimapViewWidth <= 0 ) return;
		LiftMinimap();
		float perUnit = _mapView.x / Hud.MinimapViewWidth;
		var size = Hud.MinimapExtent * 2 * perUnit;
		var offset = camera.WorldPosition - Hud.MinimapCenter;
		var at = new Vector2( Vector3.Dot( offset, Hud.MinimapRight ), Vector3.Dot( offset, Hud.MinimapDown ) ) * perUnit + size * 0.5f;
		var middle = _mapView * 0.5f;

		// The way the camera faces across the ground, whatever its pitch: its forward tipped level by its up, which leans
		// the way it faces when looking down and away when looking up. Forward alone barely leans any way near straight up
		// or down. Only a camera rolled on its side leaves none, and then the map keeps its heading.
		var rotation = camera.WorldRotation;
		var facing = rotation.Forward * rotation.Up.z - rotation.Up * rotation.Forward.z;
		if ( facing.WithZ( 0 ).Length > 0.1f )
		{
			float heading = MathF.Atan2( Vector3.Dot( facing, Hud.MinimapDown ), Vector3.Dot( facing, Hud.MinimapRight ) ) * 180 / MathF.PI;
			_turn = -90 - heading;
		}
		float turn = _turn;
		UpdateMarkers( at, perUnit, turn );

		_map.Style.Left = Length.Pixels( middle.x - at.x );
		_map.Style.Top = Length.Pixels( middle.y - at.y );
		_map.Style.Width = Length.Pixels( size.x );
		_map.Style.Height = Length.Pixels( size.y );
		_pivot.Style.Set( "transform", Turn( _pivot, turn ) );

		// Letters sit on the edge of the view where their direction leaves it.
		for ( int i = 0; i < _compass.Count; i++ )
		{
			float angle = (-90 + Hud.MinimapNorth + turn + i * 360f / _compass.Count) * MathF.PI / 180;
			var direction = new Vector2( MathF.Cos( angle ), MathF.Sin( angle ) );
			var field = new Vector2( _compass[i].Style.Width?.Value ?? 0, _compass[i].Style.Height?.Value ?? 0 );
			float reach = MathF.Min( (middle.x - field.x * 0.5f) / MathF.Max( MathF.Abs( direction.x ), 1e-3f ), (middle.y - field.y * 0.5f) / MathF.Max( MathF.Abs( direction.y ), 1e-3f ) );
			var point = middle + direction * reach;
			_compass[i].Style.Left = Length.Pixels( point.x - field.x * 0.5f );
			_compass[i].Style.Top = Length.Pixels( point.y - field.y * 0.5f );
		}
	}

	// Lifts the minimap's widget so its bottom sits above the host's bottom-left box while a panel drawing it is on.
	void LiftMinimap()
	{
		if ( _lifted is null || !_lifted.IsValid() ) return;
		bool clear = false;
		foreach ( var host in Scene.GetAllComponents<PanelComponent>() )
			if ( host.Enabled && Hud.ClearOfPanels.Contains( host.GetType().Name ) ) { clear = true; break; }

		float lift = 0;
		float scale = _minimapHost.ScaleToScreen;
		if ( clear && Screen.Height > 0 && scale > 0 )
		{
			float top = Screen.Height - Screen.Width * Hud.ClearOfMargin / 100 - Hud.ClearOfHeight * Screen.Height / 1080;
			float bottom = _minimapHost.Box.Rect.Bottom + _lift * scale;
			lift = MathF.Max( 0, (bottom - top) / scale );
		}
		if ( MathF.Abs( lift - _lift ) < 0.5f ) return;
		_lift = lift;
		_lifted.Style.Top = Length.Pixels( _liftedTop - lift );
	}

	// A turn of the panel about its middle, as a transform. The engine applies a panel's transform after its parent's,
	// in the screen, about where the panel's middle lands there: under a parent seen in perspective a plain rotate()
	// drifts off the middle. So the turn is given as the matrix that undoes the parent's projection, turns in the
	// parent's plane, and projects again, with the engine's move to and from the landed middle taken back out.
	static string Turn( Panel panel, float degrees )
	{
		if ( panel.Parent?.GlobalMatrix is not { } screenToParent )
			return string.Create( CultureInfo.InvariantCulture, $"rotate({degrees}deg)" );
		var projection = screenToParent.Inverted;
		var middle = new Vector3( panel.Box.Rect.Center.x, panel.Box.Rect.Center.y, 0 );
		var landed = projection.Transform( middle );
		var turn = Matrix.CreateTranslation( -middle ) * Matrix.CreateRotationZ( degrees ) * Matrix.CreateTranslation( middle );
		var m = Matrix.CreateTranslation( landed ) * screenToParent * turn * projection * Matrix.CreateTranslation( -landed );
		return string.Create( CultureInfo.InvariantCulture,
			$"matrix3d({m.M11},{m.M12},{m.M13},{m.M14},{m.M21},{m.M22},{m.M23},{m.M24},{m.M31},{m.M32},{m.M33},{m.M34},{m.M41},{m.M42},{m.M43},{m.M44})" );
	}

	static Panel Box( Panel parent, Vector2 at, Vector2 size )
	{
		var panel = new Panel();
		parent.AddChild( panel );
		panel.Style.Position = PositionMode.Absolute;
		panel.Style.Left = Length.Pixels( at.x );
		panel.Style.Top = Length.Pixels( at.y );
		panel.Style.Width = Length.Pixels( size.x );
		panel.Style.Height = Length.Pixels( size.y );
		panel.Style.PointerEvents = PointerEvents.None;
		return panel;
	}
}
