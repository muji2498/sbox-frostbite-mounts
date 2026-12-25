using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Levels;

namespace FrostbiteMounts;

/// <summary>
/// A lump of a broken wall, lying about for a while. Each player's machine has its own.
/// </summary>
public sealed class FrostbiteDebris : Component
{
	// Lumps leave a break this fast, in inches a second, and turn this fast.
	const float Speed = 90, Spin = 4;

	// Seconds it takes to shrink away.
	const float Fade = 1;

	string _kind;
	float _life;
	TimeSince _born;
	Vector3 _scale;

	/// <summary>
	/// Drops a part of a mesh: where it's drawn at a place, or anywhere within bounds there.
	/// </summary>
	internal static void Drop( string mountName, LevelDebris debris, int part, Transform place, BBox? within, Vector3 from )
	{
		if ( Sandbox.Mounting.Directory.Get( mountName ) is not FrostbiteGameMount mount || Game.ActiveScene is not { } scene
			|| FrostbiteModelLoader.Parts( mount, debris.Mesh, new[] { part } ) is not { } model ) return;

		// The oldest make way.
		var others = scene.GetAllComponents<FrostbiteDebris>().Where( d => d._kind == debris.Mesh ).OrderByDescending( d => (float)d._born ).ToList();
		foreach ( var old in others.Take( others.Count + 1 - Math.Max( debris.MostAtOnce, 1 ) ) ) old.GameObject.Destroy();

		var go = new GameObject( true, "Debris" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.Tags.Add( "debris" );
		if ( within is { } bounds )
		{
			var rotation = Rotation.Random;
			go.WorldTransform = new Transform( place.PointToWorld( bounds.RandomPointInside ) - rotation * model.Bounds.Center, rotation );
		}
		else go.WorldTransform = place;
		go.AddComponent<ModelRenderer>().Model = model;
		go.AddComponent<ModelCollider>().Model = model;
		var body = go.AddComponent<Rigidbody>();
		var centre = go.WorldTransform.PointToWorld( model.Bounds.Center );
		body.Velocity = (centre - from).Normal * Speed * Random.Shared.Float( 0.3f, 1 ) + Vector3.Random * Speed * 0.3f;
		body.AngularVelocity = Vector3.Random * Spin;

		var lump = go.AddComponent<FrostbiteDebris>();
		lump._kind = debris.Mesh;
		lump._life = MathF.Max( debris.Lifetime, Fade ) * Random.Shared.Float( 0.8f, 1 );
		lump._born = 0;
		lump._scale = go.WorldScale;
	}

	protected override void OnUpdate()
	{
		float left = _life - _born;
		if ( left <= 0 ) GameObject.Destroy();
		else if ( left < Fade ) WorldScale = _scale * MathF.Max( left / Fade, 0.05f );
	}
}
