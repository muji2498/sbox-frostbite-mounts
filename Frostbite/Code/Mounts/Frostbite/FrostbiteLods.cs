using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Frostbite.Resources;

namespace FrostbiteMounts;

/// <summary>
/// Picks the level of detail each of a level's meshes draws, and stops drawing the ones too small on screen to see.
/// </summary>
public sealed class FrostbiteLods : Component
{
	// A model's LOD switch distances, in inches from the camera, and the share of the screen it stops drawing under.
	internal static readonly ConcurrentDictionary<string, MeshLodGroup> Groups = new();

	/// <summary>
	/// Scales every switch and cull distance: over 1 keeps the full detail, and what's small, further out.
	/// </summary>
	[Property, Range( 0.25f, 4 )] public float DistanceScale { get; set; } = 1;

	/// <summary>
	/// Draws every mesh however small it gets on screen.
	/// </summary>
	[Property] public bool NoCulling { get; set; }

	const int Slices = 8;
	// How often (seconds) the level's meshes are gathered again, for ones made since.
	const float Regather = 10;

	readonly List<(ModelRenderer Renderer, MeshLodGroup Group)> _renderers = new();
	TimeSince _gathered = Regather;
	int _slice;

	protected override void OnUpdate()
	{
		if ( _gathered >= Regather ) Gather();
		if ( Scene.Camera is not { } camera || _renderers.Count == 0 ) return;
		var eye = camera.WorldPosition;
		float scale = DistanceScale > 0 ? DistanceScale : 1;
		float cullFactor = NoCulling ? 0 : CullFactor( camera );
		for ( int i = _slice++ % Slices; i < _renderers.Count; i += Slices )
		{
			var (renderer, group) = _renderers[i];
			if ( !renderer.IsValid() ) continue;
			var bounds = renderer.Bounds;

			// Drawn until its bounding sphere covers less of the screen than its group allows.
			if ( renderer.SceneObject is { } sceneObject )
			{
				float radius = bounds.Size.Length * 0.5f;
				bool shown = cullFactor <= 0 || group.CullScreenArea <= 0
					|| Vector3.DistanceBetween( bounds.Center, eye ) / scale < radius * cullFactor / MathF.Sqrt( group.CullScreenArea );
				if ( sceneObject.RenderingEnabled != shown ) sceneObject.RenderingEnabled = shown;
				if ( !shown ) continue;
			}

			var distances = group.Distances;
			if ( distances.Length == 0 ) continue;
			// A lightmapped mesh draws a copy made from one level, which has no others.
			if ( renderer.LightmapOffset.HasValue )
			{
				if ( renderer.LodOverride.HasValue ) renderer.LodOverride = null;
				continue;
			}
			// To the nearest of it: a building is as near as its nearest wall.
			float distance = Vector3.DistanceBetween( Vector3.Max( bounds.Mins, Vector3.Min( eye, bounds.Maxs ) ), eye ) / scale;
			int lod = 0;
			while ( lod < distances.Length && distance >= distances[lod] ) lod++;
			if ( renderer.LodOverride != lod ) renderer.LodOverride = lod;
		}
	}

	protected override void OnDisabled()
	{
		foreach ( var (renderer, _) in _renderers )
			if ( renderer.IsValid() && renderer.SceneObject is { RenderingEnabled: false } sceneObject ) sceneObject.RenderingEnabled = true;
		_gathered = Regather;
	}

	// The distance, in bounding radii, at which a sphere covers 1% of the screen; zooming in pushes it out.
	// A sphere of radius r at distance d covers pi r^2 / (4 d^2 tan^2(fov_v / 2) aspect) of it.
	static float CullFactor( CameraComponent camera )
	{
		float aspect = Screen.Aspect > 0 ? Screen.Aspect : 1;
		float tan = MathF.Tan( camera.View.FieldOfView.DegreeToRadian() * 0.5f );
		if ( camera.FovAxis == CameraComponent.Axis.Horizontal ) tan /= aspect;
		if ( !(tan > 0) || !float.IsFinite( tan ) ) return 0;
		return MathF.Sqrt( MathF.PI * 100 / (4 * tan * tan * aspect) );
	}

	void Gather()
	{
		_gathered = 0;
		_renderers.Clear();
		foreach ( var renderer in GameObject.Components.GetAll<ModelRenderer>( FindMode.EverythingInDescendants ) ) Add( renderer );
	}

	void Add( ModelRenderer renderer )
	{
		if ( renderer.Model is { } model && model.ResourcePath is { } path && Groups.TryGetValue( path, out var group ) ) _renderers.Add( (renderer, group) );
	}

	/// <summary>Takes in the meshes of an object that comes in as the level plays.</summary>
	internal void Add( GameObject go )
	{
		foreach ( var renderer in go.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) ) Add( renderer );
	}

	/// <summary>Does something with every mesh drawn, and none held to a level of detail picked for the camera.</summary>
	internal void WithAllShown( Action act )
	{
		var hidden = new List<SceneObject>();
		var held = new List<(ModelRenderer Renderer, int? Lod)>();
		foreach ( var (renderer, _) in _renderers )
		{
			if ( !renderer.IsValid() ) continue;
			if ( renderer.SceneObject is { RenderingEnabled: false } sceneObject )
			{
				sceneObject.RenderingEnabled = true;
				hidden.Add( sceneObject );
			}
			if ( !renderer.LodOverride.HasValue ) continue;
			held.Add( (renderer, renderer.LodOverride) );
			renderer.LodOverride = null;
		}
		try { act(); }
		finally
		{
			foreach ( var sceneObject in hidden ) if ( sceneObject.IsValid() ) sceneObject.RenderingEnabled = false;
			foreach ( var (renderer, lod) in held ) if ( renderer.IsValid() ) renderer.LodOverride = lod;
		}
	}
}
