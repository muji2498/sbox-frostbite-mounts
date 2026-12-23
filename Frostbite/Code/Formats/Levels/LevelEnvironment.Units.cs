using System;

namespace Frostbite.Levels;

/// <summary>
/// The light units of an environment's files. Engines before physically based lighting give lights relative to each other. Later
/// ones give the sun's illuminance in lux (SunIntensity), the sky's, fog's and sky box's luminance in nits and the camera's
/// exposure as an EV100 range: those are brought to the scene's scale by what the camera shows as white at a reference EV100.
/// </summary>
public sealed partial class LevelEnvironment
{
	// An auto exposure range wider than this (stops) is one left at its defaults, its middle saying nothing of the level.
	const float WidestRange = 12;

	// The reference where a level gives neither an exposure range nor a sun: a lit interior.
	const float InteriorEv = 8;

	Vector3 _sunColor = Vector3.One;
	float? _sunIlluminance;
	float _sunScale;
	Vector3 _skyBoxSkyColor, _skyBoxGroundColor, _skyBoxSunLightColor, _skyBoxBackLightColor;
	Vector3 _fogColor;
	float _skyLuminance = 1;
	float _minExposure, _maxExposure;
	(float Min, float Max)? _exposureValues;
	float _referenceEv = InteriorEv;

	/// <summary>
	/// Whether the environment's lights are in physical units.
	/// </summary>
	public bool Photometric => _sunIlluminance is not null;

	/// <summary>What the level's luminances are brought to the scene's scale by.</summary>
	public float LuminanceToScene => Photometric ? 1 / WhiteLuminance( _referenceEv ) : 1;

	// The scene's sun is the luminance of a white surface facing it: a matte one sends back its illuminance over pi.
	float SunToScene => _sunIlluminance is { } lux ? lux / MathF.PI * LuminanceToScene : 1;

	// The luminance (nits) a camera at an EV100 shows as white: saturation based sensitivity, through a lens that passes 65%.
	static float WhiteLuminance( float ev ) => 1.2f * MathF.Pow( 2, ev );

	float ExposureAt( float ev ) => MathF.Pow( 2, _referenceEv - ev );

	// Set once from the level's own environment: what's overlaid on it stays in its scale, so one can fade to the other.
	void SetReference()
	{
		// An incident light meter's reading of the sun.
		float metered = _sunIlluminance is > 1 and var lux ? MathF.Log2( lux / 2.5f ) : InteriorEv;
		_referenceEv = _exposureValues is not { } ev ? metered
			: ev.Max - ev.Min <= WidestRange ? (ev.Min + ev.Max) / 2
			: Math.Clamp( metered, ev.Min, ev.Max );
	}
}
