using System;
using System.Collections.Generic;
using System.Linq;

namespace FrostbiteMounts;

/// <summary>
/// Something fixed to a building that comes apart, a radiator or its window frames say: it goes with the piece of wall it's on.
/// </summary>
public sealed class FrostbiteFixture : Component
{
	[Property] public string Mount { get; set; }
	[Property] public string Mesh { get; set; }

	/// <summary>
	/// The name hash of the object variation that gives it other shaders; 0 for none.
	/// </summary>
	[Property] public uint Variation { get; set; }

	/// <summary>
	/// The parts of its mesh that go each by itself; none for one that goes whole.
	/// </summary>
	[Property] public int[] Parts { get; set; }

	// How far out of a piece of wall, in inches, what's on it can stand.
	const float Reach = 8;

	internal static bool Within( BBox piece, BBox thing ) => piece.Grow( Reach ).Contains( thing );

	GameObject[] _parts;

	Model PartOf( int part ) => Sandbox.Mounting.Directory.Get( Mount ) is FrostbiteGameMount { Database: not null } mount ? FrostbiteModelLoader.PlacedPart( mount, Mesh, part, Variation ) : null;

	/// <summary>
	/// Takes what's on a piece of wall away, given what tells whether something at a place, with its bounds there, is.
	/// </summary>
	internal void Lose( Func<Transform, BBox, bool> on )
	{
		if ( Parts is not { Length: > 0 } )
		{
			if ( Components.Get<ModelRenderer>( true )?.Model is not { } model || !on( WorldTransform, model.Bounds ) ) return;
			// One that's damaged by itself leaves its wreck.
			if ( Components.Get<FrostbiteDestructible>() is { } prop ) prop.Ruin();
			else GameObject.Enabled = false;
			return;
		}
		var lost = Enumerable.Range( 0, Parts.Length ).Where( i => _parts?[i] is not { Enabled: false } && PartOf( Parts[i] ) is { } part && on( WorldTransform, part.Bounds ) ).ToList();
		if ( lost.Count == 0 ) return;
		_parts ??= Split();
		foreach ( int i in lost ) _parts[i].Enabled = false;
	}

	GameObject[] Split()
	{
		var whole = Components.Get<ModelRenderer>();
		var collider = Components.Get<Collider>( true );
		var parts = Parts.Select( part =>
		{
			var go = new GameObject( GameObject, true, $"Part {part}" );
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			if ( PartOf( part ) is not { } model ) return go;
			var renderer = go.AddComponent<ModelRenderer>();
			renderer.Model = model;
			// The lightmaps go by it.
			if ( whole is not null ) renderer.Tint = whole.Tint;
			if ( collider is not null ) go.AddComponent<ModelCollider>().Static = true;
			return go;
		} ).ToArray();
		if ( whole is not null ) whole.Enabled = false;
		collider?.Destroy();
		return parts;
	}
}
