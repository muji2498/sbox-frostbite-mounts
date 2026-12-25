namespace FrostbiteMounts;

/// <summary>
/// What a blast hits with. It's on the object that deals the blast's damage, which names it as the weapon.
/// </summary>
public sealed class FrostbiteBlast : Component
{
	/// <summary>
	/// The material, in a level's material grid (-1: not known).
	/// </summary>
	[Property] public int Material { get; set; } = -1;
}
