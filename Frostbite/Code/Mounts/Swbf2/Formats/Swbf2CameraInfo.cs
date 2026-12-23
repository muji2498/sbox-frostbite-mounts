using System;
using Frostbite.Ant;

namespace FrostbiteMounts.Swbf2;

/// <summary>
/// Where STAR WARS Battlefront II's third person camera stands, from the defaults of the animation states its placement is
/// worked out from. Lengths are in metres.
/// </summary>
public sealed class Swbf2CameraInfo
{
	/// <summary>The height above the feet the camera turns around, standing and crouched.</summary>
	public float Height { get; init; } = 1.79f;
	public float CrouchedHeight { get; init; } = 1.32f;
	/// <summary>How far to the right or left of the soldier it stands.</summary>
	public float Side { get; init; } = 0.45f;
	/// <summary>How far behind.</summary>
	public float Distance { get; init; } = 2.25f;

	/// <summary>The states' defaults, or the game's usual ones for any the animations don't have.</summary>
	public static Swbf2CameraInfo Read( Ant2Library animations )
	{
		if ( animations is null ) return new();

		float Value( string name, float fallback )
		{
			foreach ( var state in animations.OfType( "FloatAsset" ) )
				if ( state.Name == name ) return state.Get( "Default", fallback );
			return fallback;
		}

		float start = 1.69f;
		foreach ( var state in animations.OfType( "Vector3Asset" ) )
			if ( state.Name == "Game.Camera3P.StartPos.Vec3" && state["Default"] is AntObject at ) start = at.Get( "y", start );

		return new Swbf2CameraInfo
		{
			Height = start + Value( "Game.Camera3P.Y.Float", 0.1f ),
			CrouchedHeight = start + Value( "Game.Camera3P.Y-Crouch.Float", -0.37f ),
			Side = MathF.Abs( Value( "Game.Camera3P.X-Right.Float", 0.45f ) ),
			Distance = Value( "Game.Camera3P.Z.Float", 2.25f ),
		};
	}
}
