using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Levels;

namespace FrostbiteMounts;

/// <summary>
/// Shader values a level's timelines animate on a mesh.
/// </summary>
[Title( "Frostbite Shader Values" ), Category( "Frostbite" ), Icon( "tune" )]
public sealed class FrostbiteShaderValues : Component
{
	public sealed class Value
	{
		public int Timeline { get; set; }
		public int Track { get; set; }
		public string Name { get; set; }
		public Vector4 Rest { get; set; }

		/// <summary>
		/// What each of the value's first three components adds to the mesh's glow.
		/// </summary>
		public Vector3 GlowX { get; set; }
		public Vector3 GlowY { get; set; }
		public Vector3 GlowZ { get; set; }
	}

	/// <summary>
	/// Whether the values drive the mesh's glow: GlowBase, plus each value's share.
	/// </summary>
	[Property] public bool Glows { get; set; }
	[Property] public Vector3 GlowBase { get; set; }

	[Property] public List<Value> Values { get; set; } = new();
	[Property] public string Shader { get; set; }
	[Property] public string Mask { get; set; }

	static readonly Dictionary<string, Material> Materials = new();
	[Property] public string FlashValue { get; set; }

	/// <summary>
	/// The light's brightness per unit of the value, its colour and reach in units.
	/// </summary>
	[Property] public float FlashScale { get; set; } = 0.02f;
	[Property] public Color FlashColor { get; set; } = new( 0.8f, 0.85f, 1f );
	[Property] public float FlashRadius { get; set; } = 60000;

	FrostbiteLogic _logic;
	ModelRenderer _renderer;
	PointLight _light;

	protected override void OnStart()
	{
		_logic = Components.GetInAncestors<FrostbiteLogic>();
		_renderer = Components.Get<ModelRenderer>();
		if ( _renderer is not null && !string.IsNullOrEmpty( Shader ) )
		{
			if ( !Materials.TryGetValue( Shader, out var material ) || !material.IsValid() )
				Materials[Shader] = material = Material.Create( System.IO.Path.GetFileNameWithoutExtension( Shader ), Shader );
			_renderer.MaterialOverride = material;
			_renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			if ( !string.IsNullOrEmpty( Mask ) && Texture.Load( Mask ) is { IsError: false } mask ) _renderer.Attributes.Set( "LightningMask", mask );
		}
		if ( !string.IsNullOrEmpty( FlashValue ) )
		{
			// Halfway up the bolt, where its light falls across the most of the map.
			var go = new GameObject( GameObject, false, "Flash" ) { Flags = GameObjectFlags.NotSaved };
			if ( _renderer?.Model is { } model ) go.LocalPosition = model.Bounds.Center;
			_light = go.AddComponent<PointLight>();
			_light.Radius = FlashRadius;
			_light.Shadows = false;
			_light.LightColor = Color.Black;
		}
		Apply();
	}

	protected override void OnUpdate() => Apply();

	void Apply()
	{
		if ( _renderer is null ) return;
		float flash = 0;
		var glow = GlowBase;
		foreach ( var v in Values )
		{
			var value = _logic?.TimeOf( v.Timeline ) is { } t && _logic.TimelineAt( v.Timeline )?.Vectors is { } tracks && v.Track < tracks.Count
				? tracks[v.Track].At( t ) : new Vector4( v.Rest.x, v.Rest.y, v.Rest.z, v.Rest.w );
			_renderer.Attributes.Set( v.Name, new Vector4( value.x, value.y, value.z, value.w ) );
			if ( v.Name == FlashValue ) flash = MathF.Max( flash, value.x );
			glow += v.GlowX * value.x + v.GlowY * value.y + v.GlowZ * value.z;
		}
		if ( Glows ) _renderer.Attributes.Set( "FrostbiteGlow", new Vector4( MathF.Max( glow.x, 0 ), MathF.Max( glow.y, 0 ), MathF.Max( glow.z, 0 ), 1 ) );
		if ( _light is null ) return;
		_light.GameObject.Enabled = flash > 0;
		_light.LightColor = FlashColor * (flash * FlashScale);
	}
}
