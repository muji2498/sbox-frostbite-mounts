using System;

namespace FrostbiteMounts;

/// <summary>
/// How a glowing round looks: a blaster bolt's streak and the light it throws.
/// </summary>
public struct BoltLook
{
	/// <summary>The glow's colour, linear; transparent for no bolt.</summary>
	public Color Color { get; set; }
	/// <summary>The streak's length and thickness, in inches.</summary>
	public float Length { get; set; }
	public float Width { get; set; }
	/// <summary>How far its light reaches, in inches (0: no light).</summary>
	public float LightRadius { get; set; }

	public readonly bool Shown => Color.a > 0 && Length > 0 && Width > 0;
}

/// <summary>
/// Draws a round in flight as a bolt of light: a white hot core inside a coloured glow, trailing back along its flight.
/// </summary>
[Title( "Frostbite Bolt" ), Category( "Frostbite" ), Icon( "flash_on" )]
public sealed class FrostbiteBolt : Component
{
	[Property] public BoltLook Look { get; set; }

	LineRenderer _core, _glow;
	PointLight _light;
	Vector3 _start;

	protected override void OnEnabled()
	{
		var look = Look;
		_start = WorldPosition;
		var color = look.Color.WithAlpha( 1 );
		_glow = Line( color * 2.2f, look.Width * 1.15f );
		_core = Line( Color.Lerp( color, Color.White, 0.7f ) * 3.2f, look.Width * 0.35f );
		if ( look.LightRadius > 0 )
		{
			_light = new GameObject( GameObject, true, "light" ).Components.Create<PointLight>();
			_light.LightColor = color * 1.5f;
			_light.Radius = look.LightRadius;
			_light.Shadows = false;
		}
		Place();
	}

	LineRenderer Line( Color color, float width )
	{
		var line = Components.Create<LineRenderer>();
		line.UseVectorPoints = true;
		line.VectorPoints = new() { WorldPosition, WorldPosition };
		line.Color = color;
		line.Width = width;
		line.Additive = true;
		line.Opaque = false;
		line.Lighting = false;
		line.CastShadows = false;
		line.StartCap = SceneLineObject.CapStyle.Rounded;
		line.EndCap = SceneLineObject.CapStyle.Rounded;
		return line;
	}

	protected override void OnUpdate() => Place();

	// From the round back along its flight, never behind where it was fired.
	void Place()
	{
		var head = WorldPosition;
		var back = Components.Get<FrostbiteProjectile>() is { } round && round.Velocity.Length > 1 ? -round.Velocity.Normal : WorldRotation.Backward;
		float length = MathF.Min( Look.Length, (head - _start).Length );
		var tail = head + back * length;
		foreach ( var line in new[] { _glow, _core } )
		{
			if ( !line.IsValid() ) continue;
			line.VectorPoints[0] = tail;
			line.VectorPoints[1] = head;
		}
		if ( _light.IsValid() ) _light.WorldPosition = head + back * (length * 0.5f);
	}
}
