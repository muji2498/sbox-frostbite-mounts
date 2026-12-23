using System;
using Frostbite.Levels;

namespace FrostbiteMounts;

sealed partial class FrostbiteLevelLoader
{
	// The brightest channel a placed light needs, after LightScale, to be baked rather than left live.
	const float BakedLightLeast = 0.5f;

	// s&box fades a light to nothing at its radius; Frostbite's radius only cuts its light off.
	const float ReachScale = 2f;

	// Effects' lights were tuned over a flat ambient; a baked level has none.
	const float PlacedBrightness = 3f;

	// How near a lamp in physical units, in meters, its light stops growing: it has some size.
	const float LampSize = 0.25f;

	// An s&box light's color is how bright it is this far off, in inches, at an attenuation of one, and it's no brighter nearer.
	const float AttenuationDistance = 100;

	/// <summary>The tag of the lights whose light bounces (FrostbiteIndirectLight).</summary>
	public const string BouncingLight = "bouncing_light";

	// A lamp's color and attenuation in the scene. Its color there, as the sun's, is the luminance of a white surface facing it.
	static (Vector3 Color, float Attenuation) ToScene( in LevelLight lamp, float luminanceToScene )
	{
		float near = MathF.Max( lamp.Offset, LampSize * LampSize );
		float meters = AttenuationDistance / FrostbiteModelLoader.Scale;
		return (lamp.Color / (near * MathF.PI) * luminanceToScene, meters * meters / near);
	}

	void AddLights( GameObject root, LevelReader level, GameObject[] movers )
	{
		if ( level.Lights.Count == 0 ) return;
		var parent = new GameObject( root, true, "Lights" );
		int shadowed = 0;
		var area = root.Components.Get<FrostbiteLightmap>()?.Area ?? default;
		for ( int index = 0; index < level.Lights.Count; index++ )
		{
			var info = level.Lights[index];
			var (color, attenuation) = info.Photometric ? ToScene( info, level.Environment?.LuminanceToScene ?? 1 ) : (info.Color * FrostbiteEffect.LightScale, 1f);
			float max = MathF.Max( color.x, MathF.Max( color.y, color.z ) );
			if ( max < 0.01f ) continue;
			float radius = info.Radius * FrostbiteModelLoader.Scale * (info.Photometric ? 1 : ReachScale);

			var go = new GameObject( info.Mover >= 0 ? movers[info.Mover] : parent, false, info.Spot ? "Spot Light" : "Point Light" );
			var at = ToTransform( info.Transform ).WithScale( 1 );
			// A Frostbite spot shines down its back axis, an s&box one down its forward.
			if ( info.Spot ) at = at.WithRotation( at.Rotation * Rotation.FromYaw( 180 ) );
			go.WorldTransform = at;

			Light light;
			if ( info.Spot )
			{
				var spot = go.AddComponent<SpotLight>();
				spot.Radius = radius;
				spot.Attenuation = attenuation;
				// s&box's cone angles are measured from the beam's axis, Frostbite's across the whole cone.
				spot.ConeOuter = Math.Clamp( info.ConeOuter * 0.5f, 1f, 89f );
				spot.ConeInner = Math.Clamp( info.ConeInner * 0.5f, 0f, spot.ConeOuter );
				light = spot;
			}
			else
			{
				var point = go.AddComponent<PointLight>();
				point.Radius = radius;
				point.Attenuation = attenuation;
				light = point;
			}
			if ( !info.Photometric ) color *= PlacedBrightness;
			light.LightColor = new Color( color.x, color.y, color.z );
			light.Shadows = info.Shadows;
			if ( info.Shadows ) shadowed++;
			if ( !info.Specular ) light.Contribution = Light.LightContribution.Diffuse;
			else if ( !info.Diffuse ) light.Contribution = Light.LightContribution.Specular;
			if ( info.Bounces ) go.Tags.Add( BouncingLight );

			// A lamp an event spawns or takes away comes and goes with its switch.
			if ( info.Enabled >= 0 ) go.AddComponent<FrostbiteSwitched>().Enabled = info.Enabled;
			// A lightmap holds four lights a luxel, one slot each for the whole map, so dim fill lights aren't baked.
			else if ( !info.Photometric && info.Mover < 0 && max >= BakedLightLeast && area.Contains( at.Position ) )
			{
				go.Flags |= GameObjectFlags.Static;
				go.AddComponent<FrostbiteBaked>().Light = index;
			}
			go.Enabled = true;
		}
		Log.Info( $"{Host.Title}: {level.Lights.Count} lights, {shadowed} casting shadows" );
	}
}
