using System;
using System.Collections.Generic;
using Frostbite;

namespace FrostbiteMounts;

public partial class FrostbiteCombatWeapon
{
	/// <summary>
	/// The ways it fires, the first the one it starts in; the fire mode button steps through them. Empty: it fires as
	/// PrimaryAutomatic and PrimaryDelay say.
	/// </summary>
	[Property, Group( "Firing" )] public List<WeaponFireMode> FireModes { get; set; }
	[Property, Group( "Firing" )] public float RoundsPerMinute { get; set; } = 600;
	[Property, Group( "Firing" )] public int BurstCount { get; set; } = 3;
	/// <summary>
	/// The rate within a burst (0: RoundsPerMinute).
	/// </summary>
	[Property, Group( "Firing" )] public float BurstRoundsPerMinute { get; set; }
	/// <summary>
	/// Seconds after a burst before the trigger starts another.
	/// </summary>
	[Property, Group( "Firing" )] public float BurstGap { get; set; }
	/// <summary>
	/// In automatic each pull of the trigger opens with a burst at the burst rate, then the gap, then the automatic rate.
	/// </summary>
	[Property, Group( "Firing" )] public bool AutoOpensWithBurst { get; set; }

	/// <summary>
	/// The key that steps through the fire modes. A key rather than an input action: the host game's actions are its own.
	/// </summary>
	[Property, Group( "Firing" )] public string FireModeKey { get; set; } = "n";

	[Sync] public int FireModeIndex { get; set; }

	bool HasFireModes => FireModes is { Count: > 0 };

	public WeaponFireMode FireMode => HasFireModes
		? FireModes[Math.Clamp( FireModeIndex, 0, FireModes.Count - 1 )]
		: PrimaryAutomatic ? WeaponFireMode.Automatic : WeaponFireMode.Single;

	/// <summary>
	/// The mode as the game's HUD names it.
	/// </summary>
	public string FireModeName => FireMode switch
	{
		WeaponFireMode.Automatic => "AUTO",
		WeaponFireMode.Burst => "BURST",
		_ => "SINGLE",
	};

	int _appliedMode = -1;
	int _burstLeft;
	int _pullShots; // rounds this pull of the trigger has fired, for an automatic opening burst
	TimeUntil _burstReady;

	// Every machine applies the synced mode, so the host's checks of the owner's shots see its rate too.
	void ApplyFireMode()
	{
		if ( !HasFireModes || _appliedMode == FireModeIndex ) return;
		_appliedMode = FireModeIndex;
		_burstLeft = 0;
		_pullShots = 0;
		var mode = FireMode;
		PrimaryAutomatic = mode == WeaponFireMode.Automatic;
		PrimaryDelay = mode == WeaponFireMode.Burst || OpensWithBurst ? BurstInterval : AutoInterval;
	}

	float AutoInterval => 60f / Math.Clamp( RoundsPerMinute, 30, 1200 );
	float BurstInterval => BurstRoundsPerMinute > 0 ? 60f / Math.Clamp( BurstRoundsPerMinute, 30, 1200 ) : AutoInterval;
	bool OpensWithBurst => AutoOpensWithBurst && FireMode == WeaponFireMode.Automatic && BurstCount > 1;

	void ControlFireMode()
	{
		ApplyFireMode();
		if ( IsReloading ) _burstLeft = 0;
		// Let go, the next pull opens with the burst again.
		if ( OpensWithBurst && _pullShots > 0 && !Input.Down( "attack1" ) )
		{
			_pullShots = 0;
			PrimaryDelay = BurstInterval;
		}
		if ( FireModes is { Count: > 1 } && _burstLeft == 0 && !string.IsNullOrEmpty( FireModeKey ) && Input.Keyboard.Pressed( FireModeKey ) )
		{
			FireModeIndex = (Math.Clamp( FireModeIndex, 0, FireModes.Count - 1 ) + 1) % FireModes.Count;
			ApplyFireMode();
		}
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		ApplyFireMode();
	}

	// In burst a pull of the trigger fires the whole burst, then the trigger rests for the gap.
	protected override bool WantsPrimaryAttack()
	{
		if ( !HasFireModes || FireMode != WeaponFireMode.Burst || FiresProjectile ) return base.WantsPrimaryAttack();
		if ( _burstLeft > 0 ) return true;
		if ( !_burstReady || !Input.Pressed( "attack1" ) ) return false;
		_burstLeft = Math.Max( 1, BurstCount );
		return true;
	}

	void FireRound()
	{
		bool burst = _burstLeft > 0 && FireMode == WeaponFireMode.Burst;
		base.PrimaryAttack();
		if ( OpensWithBurst )
		{
			// The wait before the next round: within the burst, after it, then at the automatic rate. Set after the
			// round, as FirePrimary sets the next from PrimaryDelay before it.
			_pullShots++;
			float wait = _pullShots < BurstCount ? BurstInterval : _pullShots == BurstCount ? MathF.Max( BurstGap, AutoInterval ) : AutoInterval;
			PrimaryDelay = wait;
			SetNextPrimaryFire( wait );
		}
		if ( !burst ) return;
		_burstLeft--;
		if ( Clip1 <= 0 ) _burstLeft = 0;
		if ( _burstLeft == 0 ) _burstReady = BurstGap;
	}

	void StopBurst() => _burstLeft = 0;
}
