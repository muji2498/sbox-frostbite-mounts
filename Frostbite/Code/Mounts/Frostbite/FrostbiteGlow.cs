namespace FrostbiteMounts;

/// <summary>
/// An object's own glow colour (linear, HDR), in place of its materials': the one its object variation gives it.
/// </summary>
[Title( "Frostbite Glow" ), Category( "Frostbite" ), Icon( "light_mode" )]
public sealed class FrostbiteGlow : Component
{
	[Property, Sync] public Vector3 Color { get; set; }

	Vector3 _applied = new( float.NaN );

	protected override void OnStart() => Apply();

	protected override void OnUpdate()
	{
		if ( Color != _applied ) Apply();
	}

	void Apply()
	{
		_applied = Color;
		foreach ( var renderer in Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
			renderer.Attributes.Set( "FrostbiteGlow", new Vector4( Color.x, Color.y, Color.z, 1 ) );
	}
}
