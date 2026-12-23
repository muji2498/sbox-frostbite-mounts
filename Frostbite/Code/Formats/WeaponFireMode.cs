namespace Frostbite;

/// <summary>
/// How a weapon fires while its trigger is held: one round a pull, rounds until it's let go, or a set number a pull.
/// </summary>
public enum WeaponFireMode
{
	Single,
	Automatic,
	Burst,
}
