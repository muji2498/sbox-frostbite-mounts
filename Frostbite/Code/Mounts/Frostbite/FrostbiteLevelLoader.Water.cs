using System;
using Frostbite.Levels;

namespace FrostbiteMounts;

sealed partial class FrostbiteLevelLoader
{
	// The body sits on the box's top face, as wide and deep as the box. One spanning the level is an ocean, with waves.
	void AddWater( GameObject root, LevelReader level )
	{
		if ( level.Waters.Count == 0 ) return;
		var parent = new GameObject( root, true, "Water" );
		foreach ( var water in level.Waters )
		{
			var m = water.Transform;
			var right = new Vector3( m.M11, m.M12, m.M13 );
			var up = new Vector3( m.M21, m.M22, m.M23 );
			var forward = new Vector3( m.M31, m.M32, m.M33 );
			if ( right.Length < 0.01f || up.Length < 0.01f || forward.Length < 0.01f ) continue;

			// Unscaled: the body takes its size itself.
			var surface = m;
			surface.M41 += up.x * 0.5f; surface.M42 += up.y * 0.5f; surface.M43 += up.z * 0.5f;
			surface.M11 = right.x / right.Length; surface.M12 = right.y / right.Length; surface.M13 = right.z / right.Length;
			surface.M21 = up.x / up.Length; surface.M22 = up.y / up.Length; surface.M23 = up.z / up.Length;
			surface.M31 = forward.x / forward.Length; surface.M32 = forward.y / forward.Length; surface.M33 = forward.z / forward.Length;

			var name = water.Shader is { } shader ? shader[(shader.LastIndexOf( '/' ) + 1)..] : "water";
			var go = new GameObject( parent, true, name );
			go.WorldTransform = ToTransform( surface );

			var body = go.Components.Create<WaterBody>( false );
			// Local X is Frostbite's forward, local Y its right.
			body.Size = new Vector2( forward.Length, right.Length ) * FrostbiteModelLoader.Scale;
			body.Depth = up.Length * FrostbiteModelLoader.Scale;
			body.Ocean = forward.Length >= level.WorldSize * 0.9f && right.Length >= level.WorldSize * 0.9f;
			if ( body.Ocean )
			{
				body.Waves = true;
				body.WaveHeight = 12 * Math.Clamp( water.Waves, 0f, 4f );
			}
			// An ocean fills the view, where screen-space reflections smear, so it renders planar reflections.
			body.Reflections = body.Ocean ? WaterBody.ReflectionType.Planar : WaterBody.ReflectionType.ScreenSpace;
			body.Enabled = true;
			go.AddComponent<FrostbiteWater>();

			if ( water.Enabled >= 0 ) go.AddComponent<FrostbiteSwitched>().Enabled = water.Enabled;
		}
	}

	bool IsBoat( string mesh )
	{
		var name = mesh[(mesh.LastIndexOf( '/' ) + 1)..];
		return Frostbite.GameConventions.Under( name, Conventions.FloatingMeshPrefixes );
	}
}
