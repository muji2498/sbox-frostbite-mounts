namespace FrostbiteMounts;

/// <summary>
/// Defers navmesh generation on a level's root, and keeps it to where the level is played: its backdrop reaches further
/// than a navmesh can.
/// </summary>
public sealed class FrostbiteNavMeshDefer : Component
{
	/// <summary>Where the level is played. Empty, the navmesh covers everything.</summary>
	[Property] public BBox Area { get; set; }

	protected override void OnAwake()
	{
		if ( Scene?.NavMesh is not { } navMesh ) return;
		navMesh.DeferGeneration = true;
		if ( Area.Size.x <= 0 || Area.Size.y <= 0 ) return;
		navMesh.CustomBounds = true;
		navMesh.Bounds = Area;
	}
}
