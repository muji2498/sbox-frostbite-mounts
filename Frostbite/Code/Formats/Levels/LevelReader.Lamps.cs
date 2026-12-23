using System;
using Frostbite.Ebx;

namespace Frostbite.Levels;

/// <summary>
/// Lamps in physical units, which engines with physically based lighting place: sphere, tube, spot and rectangular lights whose
/// Intensity is the light they give off in lumens (or candela, by LightUnit), times a colour that isn't normalized.
/// </summary>
public sealed partial class LevelReader
{
	static bool IsLamp( EbxObject o ) => o?.Type is "PbrSphereLightEntityData" or "PbrTubeLightEntityData" or "PbrSpotLightEntityData" or "PbrRectangularLightEntityData";

	// LightUnit's value for an Intensity in candela.
	const int Candela = 1;

	// CastShadows is the least quality level a lamp has shadows at; past the last one it never does.
	const int NoShadows = 4;

	// A rectangular light's Shape: light thrown through a cone or a frustum spreads by OuterAngle, a straight beam doesn't.
	const int StraightBeam = 2;

	void ReadLamp( EbxObject o, Matrix at )
	{
		if ( !o.Get( "Enabled", true ) ) { Count( $"{o.Type} switched off" ); return; }
		bool diffuse = o.Get( "AffectDiffuse", true ), specular = o.Get( "AffectSpecular", true );
		float radius = o.Get( "AttenuationRadius", 1f );
		var color = o.GetObject( "Color" ) is { } c ? new Vector3( c.Get( "x", 1f ), c.Get( "y", 1f ), c.Get( "z", 1f ) ) : Vector3.One;
		color *= o.Get( "Intensity", 0f ) * o.Get( "Dimmer", 1f );
		bool spot = o.Type is "PbrSpotLightEntityData" or "PbrRectangularLightEntityData";
		// A sphere sends its lumens all round, a tube mostly to its sides, and a flat light most straight ahead.
		if ( ToInt( o["LightUnit"] ) != Candela )
			color /= o.Type switch { "PbrSphereLightEntityData" => 4 * MathF.PI, "PbrTubeLightEntityData" => MathF.PI * MathF.PI, _ => MathF.PI };
		if ( !diffuse && !specular || radius <= 0 || MathF.Max( color.x, MathF.Max( color.y, color.z ) ) <= 0 ) return;

		float outer = spot ? o.Get( "OuterAngle", 90f ) : 0, inner = spot ? o.Get( "InnerAngle", 0f ) : 0;
		if ( o.Type == "PbrRectangularLightEntityData" && ToInt( o["Shape"] ) == StraightBeam )
		{
			// The cone as wide as the beam half way along it.
			outer = 2 * MathF.Atan( MathF.Max( o.Get( "Width", 1f ), o.Get( "Height", 1f ) ) / radius ) * 180 / MathF.PI;
			inner = outer / 2;
		}
		bool shadows = o.Get( "CastShadowsEnable", true ) && ToInt( o["CastShadows"] ) < NoShadows;
		Lights.Add( new LevelLight( at, color, radius, spot, outer, inner, shadows, specular, _enabledSwitch, _mover,
			Photometric: true, Offset: o.Get( "AttenuationOffset", 0f ), Diffuse: diffuse, Bounces: o.Get( "AffectRadiosity", true ) ) );
	}
}
