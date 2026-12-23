namespace FrostbiteMounts;

/// <summary>
/// Gives a mounted gun its sounds.
/// </summary>
[Title( "Frostbite Weapon Sounds" ), Category( "Frostbite" ), Icon( "volume_up" )]
public sealed class FrostbiteWeaponSounds : Component
{
	[Property] public string Fire { get; set; }
	[Property] public string DryFire { get; set; }

	protected override void OnAwake()
	{
		base.OnAwake();
		if ( GetComponent<BaseCombatWeapon>() is not { } weapon ) return;
		if ( Event( Fire ) is { } fire ) weapon.AttackSound = fire;
		if ( Event( DryFire ) is { } dry ) weapon.DryFireSound = dry;
	}

	internal static SoundEvent Event( string path )
	{
		if ( string.IsNullOrEmpty( path ) ) return null;
		var file = SoundFile.Load( path );
		return file is null ? null : new SoundEvent { Sounds = new() { file } };
	}
}
