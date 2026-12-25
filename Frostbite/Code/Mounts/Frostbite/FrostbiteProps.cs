using System.Collections.Generic;

namespace FrostbiteMounts;

/// <summary>
/// A level's small objects that have health, spawned by the host as networked props players can select, move and wire up.
/// </summary>
public sealed class FrostbiteProps : Component
{
	public sealed class Entry
	{
		public string Model { get; set; }
		public Transform Transform { get; set; }

		/// <summary>
		/// Physics moves it in the game; the rest stand frozen until a player picks them up.
		/// </summary>
		public bool Loose { get; set; }

		/// <summary>
		/// Its own glow colour, from its object variation; null for its materials'.
		/// </summary>
		public Vector3? Glow { get; set; }
	}

	// The largest a prop gets across, in inches; bigger objects with health stay part of the level.
	internal const float LargestProp = 100;

	[Property] public List<Entry> Entries { get; set; } = new();

	readonly List<GameObject> _spawned = new();
	bool _started;

	/// <summary>Adds an object, spawned at once if the level is playing already.</summary>
	internal void Add( Entry entry )
	{
		Entries.Add( entry );
		if ( _started ) Spawn( entry );
	}

	protected override void OnStart()
	{
		_started = true;
		foreach ( var entry in Entries ) Spawn( entry );
	}

	void Spawn( Entry entry )
	{
		// Joining players get the host's props over the network.
		if ( Networking.IsActive && !Networking.IsHost || Model.Load( entry.Model ) is not { IsError: false } model ) return;
		var go = new GameObject( false, System.IO.Path.GetFileNameWithoutExtension( entry.Model ) );
		go.WorldTransform = entry.Transform;
		go.Tags.Add( "removable" );
		var prop = go.AddComponent<Prop>();
		prop.Model = model;
		prop.StartAsleep = true;
		// Without a hull of its own it gets a box of its bounds: a moving body's triangle mesh hits nothing.
		if ( (model.Physics?.Parts?.Sum( p => p.Hulls.Count() ) ?? 0) == 0 )
		{
			var box = go.AddComponent<BoxCollider>();
			box.Scale = model.Bounds.Size;
			box.Center = model.Bounds.Center;
			go.AddComponent<Rigidbody>();
		}
		if ( entry.Glow is { } glow ) go.AddComponent<FrostbiteGlow>().Color = glow;
		go.NetworkSpawn( true, null );
		if ( !entry.Loose && go.Components.Get<Rigidbody>() is { } body ) body.MotionEnabled = false;
		_spawned.Add( go );
	}

	protected override void OnDestroy()
	{
		foreach ( var go in _spawned )
			if ( go.IsValid() ) go.Destroy();
		_spawned.Clear();
	}
}
