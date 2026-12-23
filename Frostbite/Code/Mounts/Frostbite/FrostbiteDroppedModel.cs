namespace FrostbiteMounts;

/// <summary>
/// Shows a mounted gun's world model only while nobody holds it.
/// </summary>
[Title( "Frostbite Dropped Model" ), Category( "Frostbite" ), Icon( "visibility" )]
public sealed class FrostbiteDroppedModel : Component
{
	[Property] public GameObject Dropped { get; set; }

	BaseCombatWeapon _weapon;

	protected override void OnAwake()
	{
		base.OnAwake();
		_weapon = GetComponent<BaseCombatWeapon>();
		Refresh();
	}

	protected override void OnUpdate() => Refresh();

	void Refresh()
	{
		if ( !Dropped.IsValid() || !_weapon.IsValid() ) return;
		bool loose = _weapon.Inventory is null;
		if ( Dropped.Enabled != loose ) Dropped.Enabled = loose;
	}
}
