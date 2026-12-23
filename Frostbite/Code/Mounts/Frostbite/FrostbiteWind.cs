using System;

namespace FrostbiteMounts;

/// <summary>
/// The level's wind, handed to its shaders: foliage sways with it.
/// </summary>
public sealed class FrostbiteWind : Component
{
	/// <summary>The bearing the wind blows towards, in degrees.</summary>
	[Property] public float Direction { get; set; }

	/// <summary>The level's wind strength; 0 for a still day.</summary>
	[Property] public float Strength { get; set; }

	protected override void OnEnabled() => Apply();

	protected override void OnValidate() => Apply();

	protected override void OnDisabled() => Scene?.RenderAttributes.Set( "FrostbiteWind", Vector4.Zero );

	// x, y: the way it blows; z: its strength; w: 1 when set.
	void Apply()
	{
		if ( Scene is null ) return;
		float a = Direction * MathF.PI / 180f;
		Scene.RenderAttributes.Set( "FrostbiteWind", new Vector4( MathF.Cos( a ), MathF.Sin( a ), MathF.Max( Strength, 0 ), 1 ) );
	}
}
