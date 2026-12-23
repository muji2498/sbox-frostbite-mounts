using System;
using System.Linq;

namespace FrostbiteMounts;

/// <summary>
/// A boat riding the waves of the water it sits on.
/// </summary>
public sealed class FrostbiteFloating : Component
{
	/// <summary>
	/// Half the boat's length and beam, where the slope is sampled.
	/// </summary>
	[Property] public float Reach { get; set; } = 120;

	WaterBody _water;
	Transform _rest;

	protected override void OnStart()
	{
		_rest = WorldTransform;
		_water = Scene.GetAllComponents<WaterBody>().Where( Under ).OrderBy( w => MathF.Abs( _rest.Position.z - w.WorldPosition.z ) ).FirstOrDefault();
	}

	bool Under( WaterBody water )
	{
		var local = water.WorldTransform.PointToLocal( _rest.Position );
		return MathF.Abs( local.x ) <= water.Size.x / 2 && MathF.Abs( local.y ) <= water.Size.y / 2 && MathF.Abs( local.z ) < 300;
	}

	protected override void OnUpdate()
	{
		if ( _water is not { Active: true } ) return;
		var forward = _rest.Rotation.Forward.WithZ( 0 ).Normal * Reach;
		var right = _rest.Rotation.Right.WithZ( 0 ).Normal * Reach;
		float Height( Vector3 at ) => _water.SampleHeight( new Vector2( at.x, at.y ) );

		var p = _rest.Position;
		float bow = Height( p + forward ), stern = Height( p - forward );
		float port = Height( p - right ), starboard = Height( p + right );
		float rise = (bow + stern + port + starboard) / 4;
		float pitch = MathF.Atan2( bow - stern, 2 * Reach ).RadianToDegree();
		float roll = MathF.Atan2( starboard - port, 2 * Reach ).RadianToDegree();

		WorldPosition = p + Vector3.Up * rise;
		WorldRotation = _rest.Rotation * Rotation.From( -pitch, 0, roll );
	}
}
