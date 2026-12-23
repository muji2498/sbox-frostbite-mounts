using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ui;
using Sandbox.UI;

namespace FrostbiteMounts;

/// <summary>
/// A game's own HUD, shown in place of the sandbox's while its weapon is in the local player's hands.
/// It draws one of the game's UI widgets and fills named elements with the weapon's and player's state.
/// What's shown and which element shows what is the game's, set by its weapon prefab.
/// </summary>
[Title( "Frostbite HUD" ), Category( "Frostbite" ), Icon( "dashboard" )]
public sealed partial class FrostbiteHud : Component
{
	/// <summary>Whether games' own HUDs show at all: players who'd rather keep the host's turn it off.</summary>
	[ConVar( "frostbite_hud", ConVarFlags.Saved, Help = "Show a Frostbite game's own HUD and minimap in place of the host's (0 turns them off)" )]
	public static bool Shown { get; set; } = true;

	/// <summary>Shown only while its weapon is in the local player's hands; otherwise whenever the scene has a camera.</summary>
	[Property] public bool RequiresWeapon { get; set; } = true;

	/// <summary>The mount the widgets come from.</summary>
	[Property] public string Mount { get; set; }

	/// <summary>The root widget, laid out over the whole screen.</summary>
	[Property] public string Widget { get; set; }

	/// <summary>The root's height in design pixels: the screen is that many tall, and as wide as its aspect makes it.</summary>
	[Property] public float DesignHeight { get; set; } = 720;

	/// <summary>The vertical field of view the game draws its HUD's tilted elements with; 0 draws them flat.</summary>
	[Property] public float FieldOfView { get; set; }

	/// <summary>The root's elements that are shown, by instance name; empty shows them all.</summary>
	[Property] public List<string> Show { get; set; } = new();

	/// <summary>Layers left out anywhere, by name, or by name and which of its widget's layers of that name it is: "OnFoot#2".</summary>
	[Property] public List<string> HiddenLayers { get; set; } = new();

	/// <summary>
	/// Elements left out anywhere, by instance name. Here and wherever an element is named, a name may be given after that
	/// of an element it's within, "LeftAbility/Icon", to tell apart the elements of a widget placed more than once.
	/// </summary>
	[Property] public List<string> Hidden { get; set; } = new();

	/// <summary>Elements shown though the widget is laid out with them hidden or clear, as the game brings them in.</summary>
	[Property] public List<string> Revealed { get; set; } = new();

	/// <summary>"Element=image": the SVG image asset an image element shows, such as an ability's icon.</summary>
	[Property] public List<string> Images { get; set; } = new();

	/// <summary>"Element=across,down": elements moved, in design pixels, where the game stacks what shows.</summary>
	[Property] public List<string> Offsets { get; set; } = new();

	/// <summary>"Element=width": the width a line, or a polygon's line, is drawn at, in design pixels.</summary>
	[Property] public List<string> LineWidths { get; set; } = new();

	/// <summary>"Element=value": how many dashes a dashed line is as long as: "maxhealth*0.01" has one to each hundred.</summary>
	[Property] public List<string> Dashes { get; set; } = new();

	/// <summary>
	/// "Element=degrees": elements that circle the middle of their widget as the camera turns, this far clockwise from
	/// north, the world's forward. They keep the distance from the middle they're laid out at.
	/// </summary>
	[Property] public List<string> Compass { get; set; } = new();

	/// <summary>
	/// "Element=value": text elements that show a value. Values: clip, reserve, health, firemode, weapon, "quoted text",
	/// or a number as <see cref="Widths"/> gives one.
	/// </summary>
	[Property] public List<string> Texts { get; set; } = new();

	/// <summary>Text elements centred by the shapes of their characters, not the room the font gives them: a number in a ring, say.</summary>
	[Property] public List<string> CentredTexts { get; set; } = new();

	/// <summary>Elements that fade to the colour of <see cref="SpentColorOf"/> while there's no evade charge left.</summary>
	[Property, Group( "Spent" )] public List<string> Spent { get; set; } = new();
	/// <summary>The element whose colour they take.</summary>
	[Property, Group( "Spent" )] public string SpentColorOf { get; set; }
	/// <summary>Seconds to fade there and back.</summary>
	[Property, Group( "Spent" )] public float SpentFade { get; set; } = 0.4f;

	/// <summary>
	/// "Element=rest,evading": how wide a polygon's line is drawn, or how big a repeated shape, in design pixels, at rest
	/// and while the player evades.
	/// </summary>
	[Property, Group( "Evading" )] public List<string> Swells { get; set; } = new();
	/// <summary>Seconds to swell and to settle.</summary>
	[Property, Group( "Evading" )] public float SwellTime { get; set; } = 0.5f;
	/// <summary>Seconds a meter showing the evade charges takes to reach a new value.</summary>
	[Property, Group( "Evading" )] public float EvadeMeterTime { get; set; }

	/// <summary>"Element=health|clip|evade|evadespent" (evadespent is what evade leaves), or a share from 0 to 1: lines and bars drawn as long as the share of their whole the value is.</summary>
	[Property] public List<string> Meters { get; set; } = new();

	/// <summary>"Element=value": shapes repeated round their centre drawn that many times, evenly spread. Values: evadecharges.</summary>
	[Property] public List<string> Repeats { get; set; } = new();

	/// <summary>
	/// "Element=value": elements as wide, in design pixels, as a value, which may be multiplied and then have a number added
	/// or taken away: "maxhealth", "maxhealth*0.5+146" or "120". "maxhealth>300" is never less than 300. Any other name is a property of the owner's components, or
	/// of what one holds: "PlayerData.Kills". A line's points stretch with it, and what's laid out against its edges follows it.
	/// </summary>
	[Property] public List<string> Widths { get; set; } = new();

	/// <summary>"Element=value": elements as tall as a value, given as for <see cref="Widths"/>.</summary>
	[Property] public List<string> Heights { get; set; } = new();

	/// <summary>
	/// "Element=state": elements shown only in a state. States: reload (the clip is low and there's ammo to load), empty (no ammo at all).
	/// </summary>
	[Property] public List<string> ShownWhen { get; set; } = new();

	/// <summary>Elements that fade out and back while they show, from fully shown each time they appear: a hint that wants noticing.</summary>
	[Property, Group( "Flash" )] public List<string> Flashing { get; set; } = new();
	/// <summary>Seconds from fully shown to faded and back.</summary>
	[Property, Group( "Flash" )] public float FlashPeriod { get; set; } = 1;
	[Property, Group( "Flash" )] public float FlashMinOpacity { get; set; } = 0.2f;

	/// <summary>
	/// "Element=action": elements drawn as the key bound to an input action, its name in a frame: the key a hint asks for.
	/// </summary>
	[Property, Group( "Keys" )] public List<string> Keys { get; set; } = new();
	/// <summary>A text element whose font and colour the keys' names are drawn in.</summary>
	[Property, Group( "Keys" )] public string KeyTextStyle { get; set; }
	[Property, Group( "Keys" )] public float KeyTextSize { get; set; } = 14;
	/// <summary>The frame's height, centred in its element; it is square for a short name and widens to fit a longer one.</summary>
	[Property, Group( "Keys" )] public float KeyHeight { get; set; } = 22;
	[Property, Group( "Keys" )] public float KeyCornerRadius { get; set; } = 4;

	/// <summary>Text elements that grow and settle back when the value they show changes enough.</summary>
	[Property] public List<FrostbiteHudPulse> Pulses { get; set; } = new();

	/// <summary>A backdrop area, by the name of the dummy that shapes it, that opens upward while a <see cref="ShownWhen"/> element shows: room for a reload hint, say.</summary>
	[Property, Group( "Reveal" )] public string RevealBackdrop { get; set; }
	[Property, Group( "Reveal" )] public float RevealHeight { get; set; }
	/// <summary>How quickly it opens and closes: the share of the way left it covers in a second's 1/n.</summary>
	[Property, Group( "Reveal" )] public float RevealSpeed { get; set; } = 10;

	/// <summary>What the fire mode shows.</summary>
	[Property] public string FireMode { get; set; }

	/// <summary>Below this fraction of a full clip the reload state is on.</summary>
	[Property] public float LowClip { get; set; } = 0.25f;

	/// <summary>The font family text is drawn in where the game's font can't be read.</summary>
	[Property] public string FontFamily { get; set; } = "Roboto";

	/// <summary>Texture ids for the crosshair: a line drawn out at the spread on four sides, and a centre dot. Empty draws no crosshair.</summary>
	[Property, Group( "Crosshair" )] public string CrosshairLine { get; set; }
	[Property, Group( "Crosshair" )] public string CrosshairDot { get; set; }

	/// <summary>
	/// Degrees clockwise from up each crosshair line stands at, turned to face out; none for four, above, below and
	/// either side. Lines and dots name a texture id, or a vector shape asset where no texture id is mapped.
	/// </summary>
	[Property, Group( "Crosshair" )] public List<float> CrosshairLineAngles { get; set; } = new();

	/// <summary>The least gap, in the HUD's design pixels, between the centre and the crosshair's lines, however tight the spread.</summary>
	[Property, Group( "Crosshair" )] public float CrosshairGap { get; set; } = 4;

	/// <summary>A texture id drawn around the centre, as wide as the spread within <see cref="CrosshairRingScale"/> times its own size: a shotgun's circle, say.</summary>
	[Property, Group( "Crosshair" )] public string CrosshairRing { get; set; }
	[Property, Group( "Crosshair" )] public Vector2 CrosshairRingScale { get; set; } = Vector2.One;
	/// <summary>The ring's texture is its top left quarter, mirrored for the other three.</summary>
	[Property, Group( "Crosshair" )] public bool CrosshairRingQuarter { get; set; }
	[Property, Group( "Crosshair" )] public Color CrosshairColor { get; set; } = Color.White;
	[Property, Group( "Crosshair" )] public bool CrosshairHidesWhileAiming { get; set; } = true;

	/// <summary>The host game's HUD panels this replaces while it shows, by type name: the sandbox's health and ammo.</summary>
	[Property] public List<string> ReplacedPanels { get; set; } = new() { "Vitals" };

	/// <summary>Whether it's on screen, in place of the host's own HUD and the weapon's crosshair.</summary>
	public bool Showing => _screen.IsValid();

	GameObject _screen;
	readonly List<PanelComponent> _replaced = new();

	internal BaseCombatWeapon Weapon => GetComponent<BaseCombatWeapon>();
	internal FrostbiteMovement Movement => GetComponent<FrostbiteMovement>();

	protected override void OnUpdate()
	{
		bool wanted = Shown && (RequiresWeapon
			? Weapon is { IsValid: true } weapon && weapon.IsActive && weapon.Owner is { IsValid: true } owner && !owner.IsProxy
			: Scene.Camera.IsValid());
		if ( wanted == _screen.IsValid() ) return;
		if ( wanted ) Open();
		else Close();
	}

	protected override void OnDisabled() => Close();

	void Open()
	{
		if ( Sandbox.Mounting.Directory.Get( Mount ) is not FrostbiteGameMount { Database: { } db } mount || UiLibrary.Of( db ).Widget( Widget ) is null ) return;
		_screen = new GameObject( true, "Frostbite HUD" ) { NetworkMode = NetworkMode.Never };
		_screen.Flags |= GameObjectFlags.NotSaved;
		var panel = _screen.AddComponent<ScreenPanel>();
		panel.AutoScreenScale = false;
		panel.ZIndex = 50;
		_screen.AddComponent<FrostbiteHudPanel>().Hud = this;

		foreach ( var host in Scene.GetAllComponents<PanelComponent>() )
		{
			if ( !host.Enabled || !ReplacedPanels.Contains( host.GetType().Name ) ) continue;
			host.Enabled = false;
			_replaced.Add( host );
		}
	}

	void Close()
	{
		if ( _screen.IsValid() ) _screen.Destroy();
		_screen = null;
		foreach ( var panel in _replaced ) if ( panel.IsValid() ) panel.Enabled = true;
		_replaced.Clear();
	}

	/// <summary>The health of whoever holds the weapon: a Health property on any of their components.</summary>
	internal float? Health() => OwnerValue( "Health" );

	internal float? MaxHealth() => OwnerValue( "MaxHealth" );

	/// <summary>
	/// A number the weapon's owner has as a property of that name, on whichever of its components has one; a path of
	/// names, "PlayerData.Kills", goes through what the properties hold.
	/// </summary>
	internal float? OwnerValue( string path )
	{
		if ( Weapon?.Owner is not { IsValid: true } owner ) return null;
		var names = path.Split( '.' );
		foreach ( var component in owner.GameObject.Components.GetAll() )
		{
			object value = component;
			foreach ( var name in names )
				value = value is null ? null : TypeLibrary.GetType( value.GetType() )?.GetProperty( name )?.GetValue( value );
			if ( value is float or int or double ) return Convert.ToSingle( value );
		}
		return null;
	}

	internal static Dictionary<string, string> Pairs( IEnumerable<string> list ) =>
		list.Select( s => s.Split( '=', 2 ) ).Where( p => p.Length == 2 ).ToDictionary( p => p[0].Trim(), p => p[1].Trim(), StringComparer.OrdinalIgnoreCase );
}

/// <summary>A text element that pulses: it grows to a scale and back over a time when its value changes by at least so much.</summary>
public sealed class FrostbiteHudPulse
{
	[Property] public string Element { get; set; }
	[Property] public float MinChange { get; set; } = 1;
	/// <summary>Only a rise pulses: a refilled clip, say, and not every shot.</summary>
	[Property] public bool RisesOnly { get; set; }
	[Property] public float Duration { get; set; } = 0.5f;
	[Property] public float Scale { get; set; } = 1.25f;
}

/// <summary>
/// The panels of a <see cref="FrostbiteHud"/>: its widget built once, its values set every frame.
/// </summary>
public sealed partial class FrostbiteHudPanel : PanelComponent
{
	public FrostbiteHud Hud { get; set; }

	FrostbiteUiBuilder _builder;
	Panel _root;
	Dictionary<string, FrostbiteText> _texts;
	Dictionary<string, (Panel Panel, string State)> _states;
	List<(Action<float> Meter, string Value)> _meters;
	Panel[] _lines;
	float[] _lineAngles;
	Panel _dot, _ring;
	Vector2 _lineSize, _dotSize, _ringSize, _built;
	Dictionary<string, float> _widths;
	Panel _reveal;
	Rect _revealRect;
	float _revealed;
	readonly Dictionary<string, (float Value, float Since)> _pulses = new( StringComparer.OrdinalIgnoreCase );
	readonly List<(Panel Panel, float Since)> _flashing = new();
	readonly List<HudKey> _keys = new();
	// Elements circling the middle of their widget: that middle, their distance from it and where they stand from north.
	readonly List<(Panel Panel, Vector2 Middle, float Reach, float Angle)> _compassed = new();

	sealed class HudKey
	{
		public Panel Slot;
		public string Action;
		public string Name;
		public Panel Frame;
	}

	protected override void OnUpdate()
	{
		if ( !Hud.IsValid() || Panel is null ) return;
		var screen = Components.Get<ScreenPanel>();
		float scale = Screen.Height / Hud.DesignHeight;
		if ( screen is not null ) screen.Scale = scale;
		var size = new Vector2( Screen.Width / scale, Hud.DesignHeight );

		// Elements are placed against the root's edges when built, so a new aspect needs them placed again; and sized by
		// values such as the most health there is, so a new value needs them sized again.
		var widths = Widths();
		bool resized = _root is not null && !SameWidths( widths, _widths );
		if ( _root is not null && (MathF.Abs( _built.x - size.x ) > 0.5f || resized) )
		{
			_root.Delete( true );
			_root = null;
			_lines = null;
			_dot = null;
			_ring = null;
			_reveal = null;
			_pulses.Clear();
			_flashing.Clear();
			_keys.Clear();
			_compassed.Clear();
			_map = null;
			if ( resized ) _built = default;
		}
		if ( _root is null && _built != size )
		{
			// One try per size: a widget that can't be built isn't retried every frame.
			_built = size;
			_widths = widths;
			try { Build( size ); }
			catch ( Exception e ) { Log.Warning( $"{Hud.Widget}: HUD couldn't be built: {e.Message}" ); _root?.Delete( true ); _root = null; }
		}
		if ( _root is null ) return;
		Fill();
		UpdateMinimap();
		TurnCompass();
		_builder.Animate( Time.Now );
		Crosshair( size, scale );
	}

	void Build( Vector2 size )
	{
		if ( Sandbox.Mounting.Directory.Get( Hud.Mount ) is not FrostbiteGameMount { Database: { } db } mount ) return;
		var ui = UiLibrary.Of( db );
		if ( ui.Widget( Hud.Widget ) is not { } widget ) return;

		var show = Hud.Show.ToHashSet( StringComparer.OrdinalIgnoreCase );
		var hiddenLayers = Hud.HiddenLayers.ToHashSet( StringComparer.OrdinalIgnoreCase );
		var hidden = Hud.Hidden.ToHashSet( StringComparer.OrdinalIgnoreCase );
		var topLevel = widget.Layers.SelectMany( l => l.Elements ).ToHashSet( ReferenceEqualityComparer.Instance );
		var revealed = Hud.Revealed.ToHashSet( StringComparer.OrdinalIgnoreCase );
		var centred = Hud.CentredTexts.ToHashSet( StringComparer.OrdinalIgnoreCase );
		var images = FrostbiteHud.Pairs( Hud.Images );
		var lineWidths = FrostbiteHud.Pairs( Hud.LineWidths );
		var offsets = FrostbiteHud.Pairs( Hud.Offsets );
		var dashes = FrostbiteHud.Pairs( Hud.Dashes );
		var heights = FrostbiteHud.Pairs( Hud.Heights );
		var widths = _widths ?? new();
		var repeats = FrostbiteHud.Pairs( Hud.Repeats );
		// What a list gives the element being built, by any of its names.
		string Given( Dictionary<string, string> list, UiElement e ) => list.Count == 0 ? null : _builder.Names( e ).Select( n => list.GetValueOrDefault( n ) ).FirstOrDefault( v => v is not null );
		_builder = new FrostbiteUiBuilder( ui, mount )
		{
			Resize = ( e, at ) =>
			{
				if ( Given( heights, e ) is { } height ) at.y = Value( height ) ?? at.y;
				foreach ( var name in _builder.Names( e ) ) if ( widths.TryGetValue( name, out var w ) ) return new Vector2( w, at.y );
				return at;
			},
			Repeat = e => Given( repeats, e ) is { } value ? Count( value ) : null,
			Reveal = e => revealed.Count > 0 && _builder.Names( e ).Any( revealed.Contains ),
			ImageOf = e => Given( images, e ),
			CentreInk = e => centred.Count > 0 && _builder.Names( e ).Any( centred.Contains ),
			LineWidth = e => Given( lineWidths, e ) is { } value ? Value( value ) : null,
			Move = e => Given( offsets, e )?.Split( ',' ) is { Length: 2 } by ? new Vector2( Value( by[0] ) ?? 0, Value( by[1] ) ?? 0 ) : Vector2.Zero,
			Dashes = e => Given( dashes, e ) is { } value ? Value( value ) : null,
			FontFamily = Hud.FontFamily,
			PixelScale = Screen.Height / Hud.DesignHeight,
			Perspective = Hud.FieldOfView > 0 ? Hud.DesignHeight * 0.5f / MathF.Tan( Hud.FieldOfView * 0.5f * MathF.PI / 180 ) : 0,
			ShowLayer = ( l, n ) => !hiddenLayers.Contains( l.Name ?? "" ) && !hiddenLayers.Contains( $"{l.Name}#{n}" ),
			ShowElement = e => !_builder.Names( e ).Any( hidden.Contains ) && (show.Count == 0 || !topLevel.Contains( e ) || show.Contains( e.InstanceName ?? "" )),
		};

		// The root stretches to the screen's aspect, so elements anchored to its edges follow the screen's.
		_root = _builder.Build( Panel, widget, new Rect( 0, size ) );

		_texts = new( StringComparer.OrdinalIgnoreCase );
		foreach ( var (name, _) in FrostbiteHud.Pairs( Hud.Texts ) )
			if ( _builder.Texts.TryGetValue( name, out var text ) ) _texts[name] = text;
		_meters = new();
		foreach ( var (name, value) in FrostbiteHud.Pairs( Hud.Meters ) )
			if ( _builder.Meters.TryGetValue( name, out var meter ) ) _meters.Add( (meter, value) );
		_states = new( StringComparer.OrdinalIgnoreCase );
		foreach ( var (name, state) in FrostbiteHud.Pairs( Hud.ShownWhen ) )
			if ( _builder.Named.TryGetValue( name, out var panel ) ) _states[name] = (panel, state);
		_flashing.Clear();
		foreach ( var name in Hud.Flashing )
			if ( name is not null && _builder.Named.TryGetValue( name, out var panel ) ) _flashing.Add( (panel, float.NaN) );
		_keys.Clear();
		foreach ( var (name, action) in FrostbiteHud.Pairs( Hud.Keys ) )
			if ( _builder.Named.TryGetValue( name, out var slot ) ) _keys.Add( new HudKey { Slot = slot, Action = action } );

		_reveal = null;
		if ( !string.IsNullOrEmpty( Hud.RevealBackdrop ) && _builder.Backdrops.TryGetValue( Hud.RevealBackdrop, out var area ) )
		{
			_reveal = area;
			_revealRect = new Rect( area.Style.Left?.Value ?? 0, area.Style.Top?.Value ?? 0, area.Style.Width?.Value ?? 0, area.Style.Height?.Value ?? 0 );
		}

		_spentDrawn = float.NaN;
		_compassed.Clear();
		foreach ( var (name, degrees) in FrostbiteHud.Pairs( Hud.Compass ) )
		{
			if ( !_builder.Named.TryGetValue( name, out var turned ) || turned.Parent is not { } around || Value( degrees ) is not { } angle ) continue;
			var middle = new Vector2( around.Style.Width?.Value ?? 0, around.Style.Height?.Value ?? 0 ) * 0.5f;
			var at = new Vector2( turned.Style.Left?.Value ?? 0, turned.Style.Top?.Value ?? 0 ) + new Vector2( turned.Style.Width?.Value ?? 0, turned.Style.Height?.Value ?? 0 ) * 0.5f;
			_compassed.Add( (turned, middle, (at - middle).Length, angle) );
		}

		BuildCrosshair();
		BuildMinimap( mount, ui );
	}

	Eased _evadeShown, _swell;

	// A value that eases to each new one it's given, quickly and then slower. A jump starts the ease; a value that creeps,
	// as a charge refills, is followed as it is.
	struct Eased
	{
		const float Jump = 0.05f;
		float _from, _to, _value;
		TimeSince _since;
		bool _set;

		public float To( float value, float seconds )
		{
			if ( !_set ) { _set = true; _from = _to = _value = value; _since = seconds; }
			if ( MathF.Abs( value - _to ) > Jump ) { _from = _value; _since = 0; }
			_to = value;
			float left = seconds > 0 ? 1 - Math.Clamp( _since / seconds, 0, 1 ) : 0;
			return _value = MathX.Lerp( _to, _from, left * left * left );
		}
	}

	// How far the spent elements have faded, 0 to 1, and how far they're drawn: NaN for as built.
	float _spent, _spentDrawn = float.NaN;

	void FadeSpent( bool spent )
	{
		if ( Hud.Spent.Count == 0 || Hud.SpentColorOf is null || !_builder.Tints.TryGetValue( Hud.SpentColorOf, out var to ) ) return;
		_spent = Math.Clamp( _spent + (spent ? 1 : -1) * Time.Delta / MathF.Max( Hud.SpentFade, 0.001f ), 0, 1 );
		// In steps, as each new colour of a text is drawn afresh.
		float step = MathF.Round( _spent * 8 ) / 8;
		if ( step == _spentDrawn ) return;
		_spentDrawn = step;
		foreach ( var name in Hud.Spent )
			if ( name is not null && _builder.Tints.TryGetValue( name, out var tint ) ) tint.Set( Color.Lerp( tint.Color, to.Color, step ) );
	}

	// Heading up: what lies north sits as far clockwise from the top as the camera has turned left of it.
	void TurnCompass()
	{
		if ( _compassed.Count == 0 || Scene.Camera is not { } camera ) return;
		float yaw = camera.WorldRotation.Yaw();
		foreach ( var (panel, middle, reach, angle) in _compassed )
		{
			if ( !panel.IsValid() ) continue;
			float turn = (yaw + angle) * MathF.PI / 180;
			var at = middle + new Vector2( MathF.Sin( turn ), -MathF.Cos( turn ) ) * reach;
			panel.Style.Left = Length.Pixels( at.x - (panel.Style.Width?.Value ?? 0) * 0.5f );
			panel.Style.Top = Length.Pixels( at.y - (panel.Style.Height?.Value ?? 0) * 0.5f );
		}
	}

	// The width each element named in Widths is given now; an element whose value isn't known keeps its own.
	Dictionary<string, float> Widths()
	{
		var widths = new Dictionary<string, float>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (name, value) in FrostbiteHud.Pairs( Hud.Widths ) )
			if ( Value( value ) is { } width ) widths[name] = MathF.Max( width, 0 );
		return widths;
	}

	// A value, multiplied by a number and with another added or taken away, and no less than one, where it gives them.
	float? Value( string expression )
	{
		static float? Number( string s ) => float.TryParse( s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n ) ? n : null;
		var e = expression.Replace( " ", "" );
		if ( e.IndexOf( '>' ) is > 0 and var at ) return Value( e[..at] ) is { } most ? MathF.Max( most, Number( e[(at + 1)..] ) ?? most ) : null;
		if ( e.Length == 0 ) return null;
		int split = e.IndexOfAny( new[] { '+', '-' }, 1 );
		var (head, tail) = split > 0 ? (e[..split], e[split..]) : (e, "0");
		int times = head.IndexOf( '*' );
		var (name, by) = times > 0 ? (head[..times], head[(times + 1)..]) : (head, "1");
		float? value = name.ToLowerInvariant() switch
		{
			"maxhealth" => Hud.MaxHealth(),
			_ => Number( name ) ?? Hud.OwnerValue( name ),
		};
		return value * Number( by ) + Number( tail );
	}

	// A count the HUD knows by name.
	int? Count( string value ) => value.ToLowerInvariant() switch
	{
		"evadecharges" => Hud.Movement is { IsValid: true, MaxEvadeCharges: > 0 } movement ? movement.MaxEvadeCharges : null,
		_ => int.TryParse( value, out var n ) ? n : null,
	};

	static bool SameWidths( Dictionary<string, float> a, Dictionary<string, float> b ) =>
		b is not null && a.Count == b.Count && a.All( p => b.TryGetValue( p.Key, out var w ) && MathF.Abs( w - p.Value ) < 0.5f );

	// Reserves past this, such as a host's unlimited ammo, show as this many.
	const int MaxReserve = 999;

	void Fill()
	{
		var weapon = Hud.Weapon;
		var movement = Hud.Movement;
		var health = Hud.Health();
		int clip = weapon?.Clip1 ?? 0, reserve = weapon?.Ammo1 ?? 0, max = Math.Max( 1, weapon?.ClipMaxSize ?? 1 );

		foreach ( var (name, value) in FrostbiteHud.Pairs( Hud.Texts ) )
		{
			if ( !_texts.TryGetValue( name, out var text ) ) continue;
			text.Text = value.ToLowerInvariant() switch
			{
				"clip" => clip.ToString(),
				"reserve" => Math.Min( reserve, MaxReserve ).ToString(),
				"health" => health is { } h ? MathF.Ceiling( MathF.Max( h, 0 ) ).ToString() : "",
				"evade" => movement is { IsValid: true } ? movement.EvadeCharges.ToString() : "",
				"firemode" => weapon is FrostbiteCombatWeapon { FireModes.Count: > 0 } modes ? modes.FireModeName : Hud.FireMode ?? "",
				"weapon" => weapon?.DisplayName ?? "",
				_ when value.Length >= 2 && value[0] == '"' && value[^1] == '"' => value[1..^1],
				_ => Value( value ) is { } number ? MathF.Round( number ).ToString( System.Globalization.CultureInfo.InvariantCulture ) : text.Text,
			};
		}

		float evade = movement is { IsValid: true } ? _evadeShown.To( movement.EvadeProgress, Hud.EvadeMeterTime ) : 0;
		foreach ( var (meter, value) in _meters ?? new() )
		{
			float? share = value.ToLowerInvariant() switch
			{
				"health" => health is { } h ? h / MathF.Max( Hud.MaxHealth() ?? 100, 1 ) : null,
				"clip" => (float)clip / max,
				"evade" => movement is { IsValid: true } ? evade : null,
				"evadespent" => movement is { IsValid: true } ? 1 - evade : null,
				_ => Value( value ),
			};
			if ( share is { } s ) meter( s );
		}

		float swell = _swell.To( movement is { IsValid: true, IsEvading: true } ? 1 : 0, Hud.SwellTime );
		foreach ( var (name, sizes) in FrostbiteHud.Pairs( Hud.Swells ) )
			if ( _builder.Thickness.TryGetValue( name, out var thicken ) && sizes.Split( ',' ) is { Length: 2 } ends
				&& Value( ends[0] ) is { } rest && Value( ends[1] ) is { } evading ) thicken( MathX.Lerp( rest, evading, swell ) );

		FadeSpent( movement is { IsValid: true, MaxEvadeCharges: > 0, EvadeCharges: 0 } );

		bool anyShown = false;
		foreach ( var (_, (panel, state)) in _states )
		{
			bool on = state.ToLowerInvariant() switch
			{
				"reload" => clip < max * Hud.LowClip && reserve > 0,
				"empty" => clip == 0 && reserve == 0,
				_ => true,
			};
			panel.Style.Display = on ? DisplayMode.Flex : DisplayMode.None;
			anyShown |= on;
		}

		if ( _reveal is not null )
		{
			float target = anyShown ? Hud.RevealHeight : 0;
			_revealed += (target - _revealed) * (1 - MathF.Exp( -Hud.RevealSpeed * Time.Delta ));
			if ( MathF.Abs( target - _revealed ) < 0.05f ) _revealed = target;
			_reveal.Style.Top = Length.Pixels( _revealRect.Top - _revealed );
			_reveal.Style.Height = Length.Pixels( _revealRect.Height + _revealed );
		}

		Pulse();
		DrawKeys();
		Flash();
	}

	// Each flashing element fades with a cosine from the moment it appears, so it always comes in fully shown.
	void Flash()
	{
		for ( int i = 0; i < _flashing.Count; i++ )
		{
			var (panel, since) = _flashing[i];
			if ( !panel.IsValid() ) continue;
			if ( panel.Style.Display == DisplayMode.None ) { _flashing[i] = (panel, float.NaN); continue; }
			if ( float.IsNaN( since ) ) _flashing[i] = (panel, since = Time.Now);
			float wave = Hud.FlashPeriod > 0 ? 0.5f + 0.5f * MathF.Cos( (Time.Now - since) / Hud.FlashPeriod * MathF.Tau ) : 1;
			panel.Style.Opacity = Hud.FlashMinOpacity + (1 - Hud.FlashMinOpacity) * wave;
		}
	}

	// The name of the key each action is bound to, in a frame; drawn again only when the binding changes.
	void DrawKeys()
	{
		foreach ( var key in _keys )
		{
			if ( !key.Slot.IsValid() ) continue;
			var name = Input.GetButtonOrigin( key.Action )?.ToUpperInvariant() ?? "";
			if ( name == key.Name ) continue;
			key.Name = name;
			key.Frame?.Delete( true );
			key.Frame = string.IsNullOrEmpty( name ) ? null : KeyFrame( key.Slot, name );
		}
	}

	Panel KeyFrame( Panel slot, string name )
	{
		var style = !string.IsNullOrEmpty( Hud.KeyTextStyle ) && _builder.Texts.TryGetValue( Hud.KeyTextStyle, out var s ) ? s : null;
		var color = style?.Color ?? Color.White;
		float size = Hud.KeyTextSize > 0 ? Hud.KeyTextSize : style?.Size ?? 14;
		var measure = new FrostbiteText { Font = style?.Font, Fallbacks = style?.Fallbacks ?? Array.Empty<UiFont>(), Size = size };
		var slotSize = new Vector2( slot.Style.Width?.Value ?? 0, slot.Style.Height?.Value ?? 0 );
		float height = Hud.KeyHeight > 0 ? Hud.KeyHeight : slotSize.y;
		// Square around a short name, with the same margin either side of a longer one.
		float width = MathF.Max( height, measure.LineWidth( name ) + height * 0.5f );
		measure.Delete( true );
		float inset = (slotSize.x - height) * 0.5f;

		var frame = new Panel();
		slot.AddChild( frame );
		frame.Style.Position = PositionMode.Absolute;
		frame.Style.Left = Length.Pixels( inset );
		frame.Style.Top = Length.Pixels( (slotSize.y - height) * 0.5f );
		frame.Style.Width = Length.Pixels( width );
		frame.Style.Height = Length.Pixels( height );
		frame.Style.PointerEvents = PointerEvents.None;

		// The outline is a layer of its own, so its width doesn't push the name off the frame's centre.
		var outline = new Panel();
		frame.AddChild( outline );
		outline.Style.Position = PositionMode.Absolute;
		outline.Style.Left = 0;
		outline.Style.Top = 0;
		outline.Style.Width = Length.Percent( 100 );
		outline.Style.Height = Length.Percent( 100 );
		outline.Style.PointerEvents = PointerEvents.None;
		outline.Style.Set( "border", string.Create( System.Globalization.CultureInfo.InvariantCulture,
			$"1px solid rgba({(int)(color.r * 255)}, {(int)(color.g * 255)}, {(int)(color.b * 255)}, {color.a})" ) );
		outline.Style.Set( "border-radius", string.Create( System.Globalization.CultureInfo.InvariantCulture, $"{Hud.KeyCornerRadius}px" ) );

		var text = new FrostbiteText
		{
			Font = style?.Font,
			Fallbacks = style?.Fallbacks ?? Array.Empty<UiFont>(),
			Size = size,
			Color = color,
			HorizontalAlignment = 2,
			VerticalAlignment = 2,
			Field = new Vector2( width, height ),
			FallbackFamily = Hud.FontFamily,
			CentreInk = true,
			Text = name,
		};
		frame.AddChild( text );
		return frame;
	}

	// A pulse starts when the number a text shows moves far enough in a frame, and swells and settles over its time.
	void Pulse()
	{
		foreach ( var pulse in Hud.Pulses )
		{
			if ( pulse?.Element is not { } name || !_texts.TryGetValue( name, out var text ) ) continue;
			if ( !float.TryParse( text.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value ) ) continue;
			if ( !_pulses.TryGetValue( name, out var last ) ) last = (value, float.NegativeInfinity);
			float change = value - last.Value;
			bool pulses = pulse.RisesOnly ? change >= pulse.MinChange : MathF.Abs( change ) >= pulse.MinChange;
			last = (value, pulses ? Time.Now : last.Since);
			_pulses[name] = last;

			float t = pulse.Duration > 0 ? (Time.Now - last.Since) / pulse.Duration : 1;
			float grow = t is >= 0 and < 1 ? (pulse.Scale - 1) * MathF.Sin( t * MathF.PI ) : 0;
			text.Style.Set( "transform", grow == 0 ? "none" : string.Create( System.Globalization.CultureInfo.InvariantCulture, $"scale({1 + grow})" ) );
		}
	}

	void BuildCrosshair()
	{
		if ( !string.IsNullOrEmpty( Hud.CrosshairLine ) && Hud.CrosshairLineAngles is { Count: > 0 } angles && PieceSize( Hud.CrosshairLine ) is { } upright )
		{
			// Drawn upright and turned to face out along its angle.
			_lineSize = upright;
			_lineAngles = angles.ToArray();
			_lines = new Panel[angles.Count];
			for ( int i = 0; i < angles.Count; i++ )
			{
				_lines[i] = Piece( Hud.CrosshairLine, _lineSize );
				_lines[i].Style.Set( "transform", string.Create( System.Globalization.CultureInfo.InvariantCulture, $"rotate({angles[i]}deg)" ) );
			}
		}
		else if ( !string.IsNullOrEmpty( Hud.CrosshairLine ) && _builder.RegionSize( Hud.CrosshairLine ) is { } line )
		{
			_lineAngles = null;
			// Lines stand upright above and below the centre, and lie flat either side.
			_lineSize = line.x > line.y ? new Vector2( line.y, line.x ) : line;
			_lines = new Panel[4];
			for ( int i = 0; i < 4; i++ )
			{
				_lines[i] = Piece( Hud.CrosshairLine, _lineSize );
				if ( i >= 2 ) _lines[i].Style.Set( "transform", "rotate(90deg)" );
				else if ( line.x > line.y ) _lines[i].Style.Set( "transform", "rotate(90deg)" );
			}
			if ( line.x > line.y ) for ( int i = 2; i < 4; i++ ) _lines[i].Style.Set( "transform", "none" );
		}
		if ( !string.IsNullOrEmpty( Hud.CrosshairDot ) && PieceSize( Hud.CrosshairDot ) is { } dot )
		{
			_dotSize = dot;
			_dot = Piece( Hud.CrosshairDot, dot );
		}
		if ( !string.IsNullOrEmpty( Hud.CrosshairRing ) && _builder.RegionSize( Hud.CrosshairRing ) is { } ring )
		{
			if ( Hud.CrosshairRingQuarter && _builder.Quartered( Hud.CrosshairRing ) is { } whole )
			{
				_ringSize = ring * 2;
				_ring = new Panel();
				_root.AddChild( _ring );
				_ring.Style.Position = PositionMode.Absolute;
				_ring.Style.Width = Length.Pixels( _ringSize.x );
				_ring.Style.Height = Length.Pixels( _ringSize.y );
				_ring.Style.PointerEvents = PointerEvents.None;
				_ring.Style.BackgroundImage = whole;
				_ring.Style.BackgroundSizeX = Length.Percent( 100 );
				_ring.Style.BackgroundSizeY = Length.Percent( 100 );
				_ring.Style.BackgroundRepeat = BackgroundRepeat.NoRepeat;
				_ring.Style.BackgroundTint = Hud.CrosshairColor;
			}
			else
			{
				_ringSize = ring;
				_ring = Piece( Hud.CrosshairRing, ring );
			}
		}
	}

	Panel Piece( string id, Vector2 size )
	{
		var panel = new Panel();
		_root.AddChild( panel );
		panel.Style.Position = PositionMode.Absolute;
		panel.Style.Width = Length.Pixels( size.x );
		panel.Style.Height = Length.Pixels( size.y );
		panel.Style.PointerEvents = PointerEvents.None;
		if ( _builder.RegionSize( id ) is not null ) _builder.SetTexture( panel, id, size, Hud.CrosshairColor );
		else _builder.SetShape( panel, id, size, Hud.CrosshairColor );
		return panel;
	}

	// A texture id's size in its atlas, or a vector shape's.
	Vector2? PieceSize( string id ) => _builder.RegionSize( id ) ?? _builder.ShapeSize( id );

	// Lines sit where the spread cone meets the screen.
	void Crosshair( Vector2 size, float scale )
	{
		if ( _lines is null && _dot is null && _ring is null ) return;
		var weapon = Hud.Weapon;
		// In third person there are no sights to look through instead.
		bool hide = weapon is FrostbiteCombatWeapon { IsAiming: true, Owner.ThirdPerson: false } && Hud.CrosshairHidesWhileAiming;
		var center = size * 0.5f;

		float fov = Scene.Camera?.FieldOfView ?? 90;
		var spread = weapon?.CurrentSpread ?? Vector2.Zero;
		float Pixels( float degrees ) => MathF.Tan( degrees * 0.5f * MathF.PI / 180 ) / MathF.Tan( fov * 0.5f * MathF.PI / 180 ) * size.x * 0.5f;
		float gapX = MathF.Max( Pixels( spread.x ), Hud.CrosshairGap ), gapY = MathF.Max( Pixels( spread.y ), Hud.CrosshairGap );

		if ( _lines is not null && _lineAngles is not null )
		{
			for ( int i = 0; i < _lines.Length; i++ )
			{
				float turn = _lineAngles[i] * MathF.PI / 180;
				var outward = new Vector2( MathF.Sin( turn ), -MathF.Cos( turn ) );
				// The gap along this line's direction, between the spread's width and height.
				float gap = MathF.Sqrt( MathF.Pow( gapX * outward.x, 2 ) + MathF.Pow( gapY * outward.y, 2 ) );
				Place( _lines[i], center + outward * (gap + _lineSize.y * 0.5f), _lineSize, hide );
			}
		}
		else if ( _lines is not null )
		{
			var half = _lineSize * 0.5f;
			Place( _lines[0], center + new Vector2( 0, -gapY - half.y ), _lineSize, hide );
			Place( _lines[1], center + new Vector2( 0, gapY + half.y ), _lineSize, hide );
			Place( _lines[2], center + new Vector2( -gapX - half.y, 0 ), _lineSize, hide );
			Place( _lines[3], center + new Vector2( gapX + half.y, 0 ), _lineSize, hide );
		}
		if ( _dot is not null ) Place( _dot, center, _dotSize, hide );
		if ( _ring is not null )
		{
			float across = Math.Clamp( 2 * MathF.Max( gapX, gapY ), _ringSize.x * Hud.CrosshairRingScale.x, _ringSize.x * MathF.Max( Hud.CrosshairRingScale.x, Hud.CrosshairRingScale.y ) );
			// Scaled rather than resized: its pieces are cut from the atlas at its own size.
			Place( _ring, center, _ringSize, hide );
			_ring.Style.Set( "transform", string.Create( System.Globalization.CultureInfo.InvariantCulture, $"scale({across / _ringSize.x})" ) );
		}
	}

	static void Place( Panel panel, Vector2 center, Vector2 size, bool hide )
	{
		panel.Style.Left = Length.Pixels( center.x - size.x * 0.5f );
		panel.Style.Top = Length.Pixels( center.y - size.y * 0.5f );
		panel.Style.Display = hide ? DisplayMode.None : DisplayMode.Flex;
	}
}
