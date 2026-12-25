using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace FrostbiteMounts;

/// <summary>
/// A level's static colliders, built disabled and turned on here once the level is playing: each costs its shapes on the main
/// thread, and a level has thousands. Those near the camera or a player come in at once, the rest a few each frame, nearest first.
/// </summary>
public sealed class FrostbiteColliders : Component
{
	/// <summary>Colliders to turn on as soon as the level plays, such as the terrain's.</summary>
	[Property] public List<Collider> First { get; set; } = new();

	/// <summary>The colliders left to turn on.</summary>
	[Property] public List<Collider> Later { get; set; } = new();

	/// <summary>How near the camera or a player, in inches, a collider is turned on the frame it's found there.</summary>
	[Property] public float Near { get; set; } = 1536;

	/// <summary>Milliseconds a frame spent turning on colliders further off.</summary>
	[Property] public float FrameBudget { get; set; } = 5;

	/// <summary>Whether every collider is in, so traces see the whole level.</summary>
	public bool Done { get; private set; }

	/// <summary>True once the level's colliders are all in, or where it has none waiting.</summary>
	public static bool Ready( Scene scene ) => scene?.GetAllComponents<FrostbiteColliders>().All( c => c.Done ) ?? true;

	/// <summary>Takes in a disabled collider to turn on, whether the level is playing already or not.</summary>
	internal void Add( Collider collider )
	{
		Later.Add( collider );
		_pending?.Add( (collider, BoundsOf( collider )) );
	}

	// More of the level is still coming in, with colliders of its own.
	bool Streaming => Components.Get<FrostbiteStreaming>() is { Done: false };

	List<(Collider Collider, BBox Bounds)> _pending;
	float _sortedAt = -1;

	// Of a frame that's slow anyway (shaders compiling, say), the share that goes to colliders, so they're in all the same.
	const float SlowFrameShare = 0.2f;

	protected override void OnStart()
	{
		foreach ( var c in First ) if ( c.IsValid() ) c.Enabled = true;
		_pending = Later.Where( c => c.IsValid() && !c.Enabled ).Select( c => (c, BoundsOf( c )) ).ToList();
		Done = _pending.Count == 0 && !Streaming;
	}

	protected override void OnUpdate()
	{
		if ( Done || _pending is null ) return;

		var watchers = Watchers();
		var clock = Stopwatch.StartNew();
		// What's near whoever is in the level comes in now, whatever it costs.
		for ( int i = _pending.Count - 1; i >= 0; i-- )
		{
			var bounds = _pending[i].Bounds;
			if ( watchers.Any( w => Distance( bounds, w ) <= Near ) ) TurnOn( i );
		}

		// The rest nearest the camera first, sorted again every so often as it moves.
		if ( _sortedAt < 0 || Time.Now - _sortedAt > 2 )
		{
			var from = watchers.FirstOrDefault();
			_pending.Sort( ( a, b ) => Distance( b.Bounds, from ).CompareTo( Distance( a.Bounds, from ) ) );
			_sortedAt = Time.Now;
		}
		double budget = Math.Max( FrameBudget, RealTime.Delta * 1000 * SlowFrameShare );
		while ( _pending.Count > 0 && clock.Elapsed.TotalMilliseconds < budget ) TurnOn( _pending.Count - 1 );

		if ( _pending.Count == 0 && !Streaming )
		{
			Done = true;
			if ( Scene.NavMesh is { IsEnabled: true } navMesh ) navMesh.SetDirty();
		}
	}

	void TurnOn( int i )
	{
		var c = _pending[i].Collider;
		_pending[i] = _pending[^1];
		_pending.RemoveAt( _pending.Count - 1 );
		if ( c.IsValid() ) c.Enabled = true;
	}

	List<Vector3> Watchers()
	{
		var list = new List<Vector3>();
		if ( Scene.Camera is { } camera ) list.Add( camera.WorldPosition );
		foreach ( var player in Scene.GetAllComponents<PlayerController>() ) list.Add( player.WorldPosition );
		return list;
	}

	static BBox BoundsOf( Collider c ) => c is ModelCollider mc && (mc.Model ?? c.Components.Get<ModelRenderer>( true )?.Model) is { } model ? model.Bounds.Transform( c.WorldTransform )
		: c is BoxCollider box ? BBox.FromPositionAndSize( box.Center, box.Scale ).Transform( c.WorldTransform )
		: new BBox( c.WorldPosition, c.WorldPosition );

	static float Distance( BBox bounds, Vector3 point ) => bounds.ClosestPoint( point ).Distance( point );
}
