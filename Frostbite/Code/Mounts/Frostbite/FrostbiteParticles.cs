using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Frostbite.Effects;
using Sandbox;

namespace FrostbiteMounts;

/// <summary>
/// Draws a particle effect's particles the way Frostbite does where s&box's sprite renderer can't: each particle on its own
/// frame of the sheet, its sprite's alpha through the emitter's alpha levels at the particle's age.
/// </summary>
[Hide]
public sealed class FrostbiteParticles : Component, Component.ExecuteInEditor
{
	// The sheet the particles are cut from, as one texture, and its frame grid.
	internal Texture Sheet { get; set; }
	internal int Across { get; set; } = 1;
	internal int Down { get; set; } = 1;
	// The share of the sheet's width its frames span (a two-half sheet's frames fill its left half).
	internal float Span { get; set; } = 1;
	internal int FrameMin { get; set; }
	internal int FrameMax { get; set; }
	internal float[] LevelMin { get; set; }
	internal float[] LevelMax { get; set; }
	internal float[] LevelScale { get; set; }
	internal bool Emissive { get; set; }
	internal bool Additive { get; set; }
	internal float Feather { get; set; } = 24;

	[StructLayout( LayoutKind.Sequential )]
	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Centre;
		[VertexLayout.TexCoord( 1 )] public Vector4 Corner;
		[VertexLayout.TexCoord( 0 )] public Vector4 Uvs;
		[VertexLayout.TexCoord( 2 )] public Vector4 Tint;
		[VertexLayout.TexCoord( 3 )] public Vector4 Levels;
	}

	static readonly Vector2[] Corners = { new( -1, -1 ), new( 1, -1 ), new( 1, 1 ), new( -1, -1 ), new( 1, 1 ), new( -1, 1 ) };

	ParticleEffect _effect;
	SceneCustomObject _object;
	GpuBuffer<Vertex> _buffer;
	Material _material;
	Vertex[] _vertices = Array.Empty<Vertex>();
	int _capacity, _drawn;
	readonly List<(float Distance, int Index)> _order = new();

	protected override void OnEnabled()
	{
		_effect = Components.Get<ParticleEffect>();
		_material = Material.FromShader( Additive
			? "shaders/frostbite/frostbite_particle_additive.shader"
			: "shaders/frostbite/frostbite_particle.shader" ).CreateCopy();
		if ( Sheet is not null ) _material.Set( "g_tSheet", Sheet );
		_material.Set( "g_flFeather", Feather );
		if ( !Additive ) _material.Set( "g_flEmissive", Emissive ? 1f : 0f );
		_object = new SceneCustomObject( Scene.SceneWorld ) { RenderOverride = Render };
		_object.Flags.IsTranslucent = true;
		_object.Flags.IsOpaque = false;
		_object.Flags.CastShadows = false;
	}

	protected override void OnDisabled()
	{
		_object?.Delete();
		_object = null;
		_buffer?.Dispose();
		_buffer = null;
	}

	// The particles as quads, back to front from the camera, into the vertex buffer the draw reads.
	protected override void OnPreRender()
	{
		if ( _object is null || _effect is null ) return;
		var particles = _effect.Particles;
		_drawn = 0;
		if ( particles is null || particles.Count == 0 || Scene.Camera is not { } view ) { _object.RenderingEnabled = false; return; }

		var camera = view.WorldPosition;
		_order.Clear();
		var mins = new Vector3( float.MaxValue );
		var maxs = new Vector3( float.MinValue );
		for ( int k = 0; k < particles.Count; k++ )
		{
			var p = particles[k];
			_order.Add( (-(p.Position - camera).LengthSquared, k) );
			mins = Vector3.Min( mins, p.Position - p.Size.x );
			maxs = Vector3.Max( maxs, p.Position + p.Size.x );
		}
		_order.Sort( ( a, b ) => a.Distance.CompareTo( b.Distance ) );

		int count = particles.Count * 6;
		if ( _vertices.Length < count ) Array.Resize( ref _vertices, Math.Max( count, _vertices.Length * 2 ) );
		float frameWidth = Span / Across, frameHeight = 1f / Down;
		// A texel in from each frame's edge, so its neighbours don't bleed in.
		float insetU = Sheet is null ? 0 : 0.5f / Sheet.Width, insetV = Sheet is null ? 0 : 0.5f / Sheet.Height;
		int frames = Across * Down, n = 0;
		foreach ( var (_, index) in _order )
		{
			var p = particles[index];
			float t = Math.Clamp( p.LifeDelta, 0, 1 );
			int frame = Math.Clamp( FrameMin + (int)(p.Rand( 6, 0 ) * (FrameMax - FrameMin + 1)), 0, frames - 1 );
			float u0 = frame % Across * frameWidth, v0 = frame / Across * frameHeight;
			var levels = new Vector4( Sample( LevelMin, t, 0 ), Sample( LevelMax, t, 1 ), Sample( LevelScale, t, 1 ), 0 );
			var tint = new Vector4( p.Color.r, p.Color.g, p.Color.b, p.Color.a * p.Alpha );
			float half = p.Size.x * 0.5f, roll = p.Angles.roll.DegreeToRadian();
			foreach ( var c in Corners )
			{
				float u = c.x < 0 ? u0 + insetU : u0 + frameWidth - insetU;
				float v = c.y > 0 ? v0 + insetV : v0 + frameHeight - insetV;
				_vertices[n++] = new Vertex
				{
					Centre = p.Position,
					Corner = new Vector4( c.x, c.y, half, roll ),
					Uvs = new Vector4( u, v, u, v ),
					Tint = tint,
					Levels = levels,
				};
			}
		}

		if ( _buffer is null || _capacity < n )
		{
			_buffer?.Dispose();
			_capacity = Math.Max( n, _capacity * 2 );
			_buffer = new GpuBuffer<Vertex>( _capacity, GpuBuffer.UsageFlags.Vertex, "frostbite particles" );
		}
		_buffer.SetData<Vertex>( _vertices.AsSpan( 0, n ), 0 );
		_drawn = n;
		_object.RenderingEnabled = true;
		_object.Transform = new Transform( Vector3.Zero );
		_object.Bounds = new BBox( mins, maxs );
	}

	void Render( SceneObject _ )
	{
		if ( _buffer is null || _drawn == 0 || _material is null ) return;
		Graphics.Draw( _buffer, _material, 0, _drawn, null, Graphics.PrimitiveType.Triangles );
	}

	// A curve sampled evenly over life, read at t; missing, its default.
	static float Sample( float[] curve, float t, float fallback )
	{
		if ( curve is null || curve.Length == 0 ) return fallback;
		float x = t * (curve.Length - 1);
		int i = Math.Min( (int)x, curve.Length - 2 );
		if ( i < 0 ) return curve[0];
		return curve[i] + (curve[i + 1] - curve[i]) * (x - i);
	}
}
