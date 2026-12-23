using System;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;

namespace FrostbiteMounts.Swbf2;

/// <summary>
/// Soldier movement and evade parameters read from STAR WARS Battlefront II's character physics and evade ability assets.
/// Lengths are in metres, speeds in m/s and times in seconds.
/// </summary>
public sealed class Swbf2MovementInfo
{
	public float WalkSpeed { get; init; } = 3.8f;
	public float SprintMultiplier { get; init; } = 1.57f;
	public float CrouchSpeed { get; init; } = 2.5f;
	public float ForwardScale { get; init; } = 1f;
	public float BackwardScale { get; init; } = 0.8f;
	public float StrafeScale { get; init; } = 0.9f;
	public float JumpHeight { get; init; } = 1.1f;

	public int EvadeCharges { get; init; } = 2;
	public float EvadeDuration { get; init; } = 0.4f;
	public float EvadeRechargeTime { get; init; } = 2.2f;

	public float SprintSpeed => WalkSpeed * SprintMultiplier;

	public static Swbf2MovementInfo Of( AssetDatabase db ) => db.Extension( Read );

	static Swbf2MovementInfo Read( AssetDatabase db )
	{
		float walk = 3.8f, sprintMult = 1.57f, crouch = 2.5f;
		float fwd = 1f, back = 0.8f, strafe = 0.9f, jumpHeight = 1.1f;

		try
		{
			if ( db.GetPartition( "gameplay/characters/defaultsoldierphysics" )?.Root is { } phys )
			{
				foreach ( var stateObj in phys.GetArray( "States" ).Select( EbxObject.From ) )
				{
					if ( stateObj is null ) continue;
					if ( stateObj.Type == "OnGroundStateData" )
					{
						foreach ( var pose in stateObj.GetArray( "PoseInfo" ).Select( EbxObject.From ) )
						{
							if ( pose is null ) continue;
							int poseType = pose.Get( "PoseType", -1 );
							if ( poseType == 0 )
							{
								walk = pose.Get( "Velocity", walk );
								sprintMult = pose.Get( "SprintMultiplier", sprintMult );
								if ( pose.GetObject( "SpeedModifier" ) is { } mod )
								{
									fwd = mod.Get( "ForwardConstant", fwd );
									back = mod.Get( "BackwardConstant", back );
									strafe = (mod.Get( "LeftConstant", strafe ) + mod.Get( "RightConstant", strafe )) * 0.5f;
								}
							}
							else if ( poseType == 1 )
							{
								crouch = pose.Get( "Velocity", crouch );
							}
						}
					}
					else if ( stateObj.Type == "JumpStateData" )
					{
						jumpHeight = stateObj.Get( "JumpHeight", jumpHeight );
					}
				}
			}
		}
		catch ( Exception e ) { db.Log?.Invoke( $"Couldn't read soldier physics: {e.Message}" ); }

		int evadeCharges = 2;
		float evadeDuration = 0.4f, evadeRecharge = 2.2f;
		try
		{
			if ( db.GetPartition( "gameplay/kits/hero/ability_evade_characterstate" )?.Root is { } evade )
			{
				evadeDuration = evade.Get( "ActiveTime", evadeDuration );
				evadeRecharge = evade.Get( "RechargeTime", evadeRecharge );
				int retrigger = evade.Get( "RetriggerCount", 0 );
				if ( retrigger > 0 ) evadeCharges = retrigger;
			}
		}
		catch ( Exception e ) { db.Log?.Invoke( $"Couldn't read evade ability: {e.Message}" ); }

		return new Swbf2MovementInfo
		{
			WalkSpeed = walk,
			SprintMultiplier = sprintMult,
			CrouchSpeed = crouch,
			ForwardScale = fwd,
			BackwardScale = back,
			StrafeScale = strafe,
			JumpHeight = jumpHeight,
			EvadeCharges = Math.Max( 1, evadeCharges ),
			EvadeDuration = Math.Clamp( evadeDuration, 0.15f, 1.2f ),
			EvadeRechargeTime = Math.Clamp( evadeRecharge, 0.5f, 10f ),
		};
	}
}
