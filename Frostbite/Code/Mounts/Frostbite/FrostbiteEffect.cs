using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Effects;
using Frostbite.Resources;

namespace FrostbiteMounts;

/// <summary>
/// One of a level's particle effects.
/// </summary>
[Title( "Frostbite Effect" ), Category( "Frostbite" ), Icon( "local_fire_department" )]
public sealed class FrostbiteEffect : Component
{
	[Property] public string Mount { get; set; }
	[Property] public string Effect { get; set; }

	/// <summary>
	/// The bearing the level's wind blows towards, in degrees.
	/// </summary>
	[Property] public float WindDirection { get; set; }
	[Property] public float WindStrength { get; set; }
	[Property] public bool OneShot { get; set; }

	/// <summary>
	/// How long a one-shot effect's looping emitters keep spawning.
	/// </summary>
	[Property] public float OneShotSeconds { get; set; } = 1.5f;

	// The most particles a second any one emitter spawns.
	const float MaxRate = 600;

	// Frostbite's light colours are in its own exposure: this brings them to s&box's.
	internal const float LightScale = 0.15f;

	// Inches beyond which an effect's light goes out, when the effect gives no cull distance of its own.
	const float LightReach = 6000;

	readonly List<(GameObject Go, EmitterInfo Info)> _emitters = new();
	readonly List<(PointLight Light, EffectLight Info, Color Color)> _lights = new();
	float _lightReach;
	TimeSince _started;
	TimeUntil? _removeAt;
	float _cull;
	bool _visible = true;

	static readonly ConcurrentDictionary<(string, string), (List<EmitterInfo> Emitters, List<EffectLight> Lights)> Read = new();
	static readonly ConcurrentDictionary<(string Mount, string Atlas, int Frame, int Across, int Down, int Halves), Texture> Frames = new();
	static readonly ConcurrentDictionary<(string, string), (int Across, int Down, int Halves)> Grids = new();
	static readonly ConcurrentDictionary<(string, string), SheetTexture> Sheets = new();

	// Read effects and cut frames are kept only for the level being loaded.
	internal static void ClearCaches()
	{
		Read.Clear();
		Frames.Clear();
		Grids.Clear();
		Sheets.Clear();
	}
	internal static List<EmitterInfo> EmittersOf( FrostbiteGameMount mount, string effect ) => ReadOf( mount, effect ).Emitters;
	internal static List<EffectLight> LightsOf( FrostbiteGameMount mount, string effect ) => ReadOf( mount, effect ).Lights;

	static (List<EmitterInfo> Emitters, List<EffectLight> Lights) ReadOf( FrostbiteGameMount mount, string effect ) =>
		mount?.Database is not { } db ? (new(), new()) : Read.GetOrAdd( (mount.Ident, effect), _ =>
		{
			var lights = new List<EffectLight>();
			try { return (EffectReader.Read( db, effect, lights ), lights); }
			catch ( Exception e ) { Log.Trace( $"effect {effect}: {e.Message}" ); return (new(), new()); }
		} );

	// Reads all it takes to play an effect once, so that it starts at once when it's needed.
	internal static void ReadAhead( FrostbiteGameMount mount, string effect )
	{
		if ( mount.Database is not { } db ) return;
		foreach ( var info in EmittersOf( mount, effect ).Where( e => Plays( e, true ) ) )
		{
			if ( db.Conventions.DrawsOwnParticles ) SheetOf( mount, info.Texture );
			else Sprites( mount, info );
		}
	}

	// Whether an emitter plays on its own: it loops, isn't a long-lived sprite, and draws a picture (heat haze needs a texture we don't have).
	internal static bool Plays( EmitterInfo e, bool oneShot = false ) => (e.Repeat || oneShot) && e.Lifetime < 100 && e.Texture is not null
		&& !e.Texture.StartsWith( "systems/", StringComparison.OrdinalIgnoreCase )
		&& !e.Name.Contains( "distortion", StringComparison.OrdinalIgnoreCase );

	// Whether an effect is ambience around the camera: all its emitters spawn around it.
	internal static bool FollowsCamera( List<EmitterInfo> emitters ) =>
		emitters.Count > 0 && emitters.All( e => e.Shape == EmitterShape.Camera );

	protected override void OnStart()
	{
		if ( Sandbox.Mounting.Directory.Get( Mount ) is not FrostbiteGameMount mount ) return;
		var all = EmittersOf( mount, Effect );
		bool followsCamera = FollowsCamera( all );
		var emitters = all.Where( e => Plays( e, OneShot ) && (followsCamera || e.Shape != EmitterShape.Camera) ).ToList();
		_cull = emitters.Count > 0 ? emitters.Max( e => e.CullDistance ) * FrostbiteModelLoader.Scale : 0;
		bool own = mount.Database.Conventions.DrawsOwnParticles;
		foreach ( var info in emitters )
		{
			// Drawn by FrostbiteParticles: one emitter, each particle on its own frame.
			if ( own )
			{
				if ( SheetOf( mount, info.Texture ) is { } sheet && Build( mount, info, null, 1, sheet ) is { } built ) _emitters.Add( (built, info) );
				continue;
			}
			var sprites = Sprites( mount, info );
			foreach ( var texture in sprites )
				if ( Build( mount, info, texture, 1f / sprites.Count ) is { } go ) _emitters.Add( (go, info) );
		}
		if ( _emitters.Count > 0 && !followsCamera )
			foreach ( var light in LightsOf( mount, Effect ) )
				AddLight( light );
		_lightReach = _lights.Count == 0 ? 0 : _cull > 0 ? MathF.Min( _cull, LightReach ) : LightReach;
		_started = 0;

		// Gone once the last emitter has stopped and its particles have died.
		if ( OneShot )
		{
			float last = emitters.Count == 0 ? 0 : emitters.Max( e => e.StartDelay + (e.Repeat ? OneShotSeconds : 0) + e.Lifetime * (1 + e.LifetimeRandom) / MathF.Max( e.TimeScale, 0.1f ) );
			_removeAt = last + 0.5f;
		}
	}

	protected override void OnDestroy()
	{
		foreach ( var (go, _) in _emitters ) go.Destroy();
		_emitters.Clear();
	}

	protected override void OnUpdate()
	{
		if ( _removeAt is { } remove && remove ) { GameObject.Destroy(); return; }
		if ( Scene.Camera is not { } camera || _emitters.Count == 0 ) return;
		var eye = camera.WorldPosition;
		foreach ( var (go, info) in _emitters )
		{
			if ( info.Shape != EmitterShape.Camera || !go.IsValid() ) continue;
			var ahead = camera.WorldRotation.Forward.WithZ( 0 ).Normal * info.CameraForward * FrostbiteModelLoader.Scale;
			go.WorldPosition = eye + ahead;
		}

		float distance = eye.Distance( WorldPosition );
		UpdateLights( distance );
		bool visible = _cull <= 0 || distance < _cull;
		if ( visible == _visible ) return;
		_visible = visible;
		foreach ( var (go, info) in _emitters )
			if ( go.IsValid() && info.Shape != EmitterShape.Camera ) go.Enabled = visible;
	}

	void AddLight( EffectLight info )
	{
		var c = info.Color * LightScale;
		if ( MathF.Max( c.x, MathF.Max( c.y, c.z ) ) < 0.01f ) return;
		var go = new GameObject( GameObject, false, "Light" );
		go.Flags |= GameObjectFlags.NotSaved;
		go.LocalTransform = FrostbiteLevelLoader.ToTransform( info.Local ).WithScale( 1 );
		var light = go.AddComponent<PointLight>();
		light.Radius = MathF.Max( info.Radius, 1 ) * FrostbiteModelLoader.Scale * 2;
		light.Shadows = false;
		light.LightColor = Color.Black;
		_lights.Add( (light, info, new Color( c.x, c.y, c.z )) );
	}

	void UpdateLights( float distance )
	{
		if ( _lights.Count == 0 ) return;
		bool near = distance < _lightReach;
		foreach ( var (light, info, color) in _lights )
		{
			if ( !light.IsValid() ) continue;
			float time = _started - info.StartDelay;
			bool on = near && time >= 0 && (info.Looping || OneShot || time < info.Lifetime || info.Lifetime <= 0);
			if ( light.GameObject.Enabled != on ) light.GameObject.Enabled = on;
			if ( !on ) continue;
			float k = info.At( time );
			// A light takes a random intensity each time it starts over.
			if ( info.RandomMax > info.RandomMin )
			{
				int cycle = info.Lifetime > 0 ? (int)(time / info.Lifetime) : 0;
				var random = new Random( HashCode.Combine( GameObject.Id, cycle ) );
				k *= info.RandomMin + (info.RandomMax - info.RandomMin) * random.NextSingle();
			}
			light.LightColor = color * k;
		}
	}

	// Most frames an emitter whose particles start on a random one is split across: a sprite renderer draws every
	// particle on the same frame.
	const int MaxStartFrames = 4;

	static List<Texture> Sprites( FrostbiteGameMount mount, EmitterInfo info )
	{
		if ( mount.Database.Conventions.RandomSpawnFrames && info.FrameMax > info.FrameMin )
		{
			int span = info.FrameMax - info.FrameMin, count = Math.Min( MaxStartFrames, span );
			var frames = Enumerable.Range( 0, count ).Select( i => info.FrameMin + i * span / count ).ToArray();
			var textures = FramesOf( mount, info.Texture, frames ).Where( t => t is not null ).ToList();
			if ( textures.Count > 0 ) return textures;
		}
		return Frame( mount, info.Texture, info.FrameMin ) is { } texture ? new List<Texture> { texture } : new List<Texture>();
	}

	GameObject Build( FrostbiteGameMount mount, EmitterInfo info, Texture texture, float share, SheetTexture sheet = null )
	{
		const float s = FrostbiteModelLoader.Scale;

		var go = new GameObject( GameObject, true, info.Name[(info.Name.LastIndexOf( '/' ) + 1)..] );
		go.Flags |= GameObjectFlags.NotSaved;
		if ( info.Shape == EmitterShape.Camera ) go.SetParent( null );
		else go.LocalTransform = FrostbiteLevelLoader.ToTransform( info.Local ).WithScale( 1 );

		var effect = go.AddComponent<ParticleEffect>();
		float rate = MathF.Min( info.SpawnRate, MaxRate ) * share;
		effect.MaxParticles = Math.Clamp( Math.Min( (int)MathF.Ceiling( info.MaxCount * share ), (int)(rate * info.Lifetime * 2) + 8 ), 1, 2000 );
		effect.TimeScale = info.TimeScale;
		effect.Lifetime = new ParticleFloat( info.Lifetime * (1 - info.LifetimeRandom), info.Lifetime * (1 + info.LifetimeRandom) );
		effect.LocalSpace = 0;
		effect.PreWarm = OneShot ? 0 : info.Lifetime / MathF.Max( info.TimeScale, 0.1f );

		var rotation = go.WorldRotation;
		var min = new Vector3( float.MaxValue ); var max = new Vector3( float.MinValue );
		foreach ( var x in new[] { info.DirectionMin.x, info.DirectionMax.x } )
			foreach ( var y in new[] { info.DirectionMin.y, info.DirectionMax.y } )
				foreach ( var z in new[] { info.DirectionMin.z, info.DirectionMax.z } )
				{
					var d = rotation * new Vector3( z, x, y ); // Frostbite's (x right, y up, z forward) in s&box axes
					min = Vector3.Min( min, d ); max = Vector3.Max( max, d );
				}
		float speedLo = info.SpeedMin * s, speedHi = info.SpeedMax * s, speed = (speedLo + speedHi) / 2;
		effect.StartVelocity = 0;
		// Moving out from the sphere they're spawned on instead: the emitter gives them their speed.
		if ( info.DirectionFromShape && info.Shape == EmitterShape.Sphere ) min = max = Vector3.Zero;
		effect.InitialVelocity = new ParticleVector3
		{
			X = new ParticleFloat( min.x * speed, max.x * speed ),
			Y = new ParticleFloat( min.y * speed, max.y * speed ),
			Z = new ParticleFloat( min.z * speed, max.z * speed ),
		};
		effect.Damping = MathF.Min( info.Drag, 10 );

		// Gravity (negative lifts) and the emitter's own push.
		var force = Vector3.Down * info.Gravity * s + rotation * new Vector3( info.Force.z, info.Force.x, info.Force.y ) * s;
		if ( force.LengthSquared > 1e-4f )
		{
			effect.Force = true;
			effect.ForceSpace = ParticleEffect.SimulationSpace.World;
			effect.ForceDirection = force;
			effect.ForceScale = 1;
		}

		if ( info.WindMultiplier > 0 && WindStrength > 0 )
		{
			float a = WindDirection * MathF.PI / 180f;
			effect.ConstantMovement = new Vector3( MathF.Cos( a ), MathF.Sin( a ), 0 ) * MathF.Min( WindStrength, 20 ) * info.WindMultiplier * 0.5f * s;
		}

		effect.ApplyShape = true;
		effect.Scale = Curve( info.SizeOverLife, info.SizeMin * s, info.SizeMax * s );
		effect.ApplyRotation = true;
		effect.Roll = new ParticleFloat( 0, 360 );

		effect.ApplyColor = true;
		effect.ApplyAlpha = true;
		var c = info.Color;
		float peak = MathF.Max( c.x, MathF.Max( c.y, c.z ) );
		if ( info.ColorOverLife is { Length: > 1 } over && peak > 1e-4f )
		{
			effect.Tint = Color.White;
			var gradient = Gradient.FromColors( over.Select( v => new Color( v.x / peak, v.y / peak, v.z / peak ) ).ToArray() );
			effect.Gradient = new ParticleGradient
			{
				Type = ParticleGradient.ValueType.Gradient,
				Evaluation = ParticleGradient.EvaluationType.Life,
				GradientA = gradient,
				GradientB = gradient,
			};
		}
		else effect.Tint = peak > 1e-4f ? new Color( c.x / peak, c.y / peak, c.z / peak ) : Color.Black;
		// HDR colours toned to what a sprite can carry.
		float bright = info.Emissive ? 6 : 2.5f;
		effect.Brightness = new ParticleFloat( MathF.Min( peak * info.BrightnessMin, bright ), MathF.Min( peak * info.BrightnessMax, bright ) );
		effect.Alpha = Curve( info.AlphaOverLife, 1, 1 );

		ParticleEmitter emitter;
		if ( info.Shape == EmitterShape.Sphere )
		{
			var sphere = go.AddComponent<ParticleSphereEmitter>();
			sphere.Radius = MathF.Max( info.ShapeSize.x, MathF.Max( info.ShapeSize.y, info.ShapeSize.z ) ) * s;
			sphere.Velocity = 0;
			if ( info.DirectionFromShape )
			{
				sphere.MinimumRadius = MathF.Min( info.ShapeInner * s, sphere.Radius );
				sphere.RadialVelocity = new ParticleFloat( speedLo, speedHi );
				if ( info.UpperHalf ) sphere.OneSidedAxes = ParticleSphereEmitter.EmitAxes.Z;
			}
			emitter = sphere;
		}
		else
		{
			var box = go.AddComponent<ParticleBoxEmitter>();
			box.Size = info.Shape == EmitterShape.Point ? Vector3.Zero : FrostbiteModelLoader.ConvertPosition( info.ShapeSize );
			emitter = box;
		}
		emitter.Rate = rate;
		emitter.Loop = !OneShot;
		emitter.Delay = info.StartDelay;
		if ( OneShot )
		{
			emitter.Duration = info.Repeat ? OneShotSeconds : 0.1f;
			if ( !info.Repeat ) { emitter.Rate = 0; emitter.Burst = Math.Clamp( (int)MathF.Ceiling( info.MaxCount * share ), 1, 200 ); }
		}

		if ( sheet is not null )
		{
			var particles = go.AddComponent<FrostbiteParticles>( false );
			particles.Sheet = sheet.Texture;
			(particles.Across, particles.Down, particles.Span) = (sheet.Across, sheet.Down, sheet.Span);
			(particles.FrameMin, particles.FrameMax) = (info.FrameMin, Math.Max( info.FrameMin, info.FrameMax ));
			(particles.LevelMin, particles.LevelMax, particles.LevelScale) = (info.AlphaLevelMin, info.AlphaLevelMax, info.AlphaLevelScale);
			particles.Emissive = info.Emissive;
			particles.Additive = info.Emissive && sheet.OpaqueAlpha;
			particles.Enabled = true;
			return go;
		}

		var renderer = go.AddComponent<ParticleSpriteRenderer>();
		renderer.Sprite = Sprite.FromTexture( texture );
		renderer.Additive = false;
		renderer.Lighting = !info.Emissive;
		renderer.Shadows = false;
		// s&box fogs a sprite's whole quad, its clear parts too.
		renderer.FogStrength = 0;
		renderer.DepthFeather = 24;
		if ( info.Shape == EmitterShape.Camera ) { renderer.CameraFadeNear = 4; renderer.CameraFadeFar = 16; }
		return go;
	}

	static ParticleFloat Curve( float[] curve, float lo, float hi )
	{
		if ( curve is null || curve.Length < 2 || curve.All( v => MathF.Abs( v - curve[0] ) < 1e-3f ) )
		{
			float k = curve is { Length: > 0 } ? curve[0] : 1;
			return new ParticleFloat( lo * k, hi * k );
		}
		Sandbox.Curve Make( float scale ) => new( curve.Select( ( v, i ) => new Sandbox.Curve.Frame( i / (float)(curve.Length - 1), v * scale ) ).ToArray() );
		return new ParticleFloat
		{
			Type = ParticleFloat.ValueType.CurveRange,
			Evaluation = ParticleFloat.EvaluationType.Life,
			CurveA = Make( lo ),
			CurveB = Make( hi ),
		};
	}

	static Texture Frame( FrostbiteGameMount mount, string atlas, int frame ) => FramesOf( mount, atlas, new[] { frame } )[0];

	// The sheet's frames, cut from one decode of it; a texture that isn't a sheet is its only frame.
	static Texture[] FramesOf( FrostbiteGameMount mount, string atlas, int[] frames )
	{
		var result = new Texture[frames.Length];
		if ( atlas is null || mount.Database is not { } db ) return result;
		try
		{
			if ( !db.Res.TryGetValue( atlas, out var res ) ) return result;
			if ( res.ResType != AtlasTexture.ResType ) { Array.Fill( result, mount.LoadTexture( atlas ) ); return result; }
			if ( AtlasTexture.Read( db.GetResData( res ) ) is not { } atlasTexture ) return result;
			var (across, down, halves) = Grids.GetOrAdd( (mount.Ident, atlas), _ => GridOf( db, atlas, atlasTexture ) );

			AtlasTexture.Sheet sheet = null;
			for ( int k = 0; k < frames.Length; k++ )
			{
				int frame = frames[k];
				var key = (mount.Ident, atlas, frame, across, down, halves);
				if ( Frames.TryGetValue( key, out var cached ) && cached.IsValid() ) { result[k] = cached; continue; }
				sheet ??= atlasTexture.Decode( db.GetChunkData( atlasTexture.ChunkId ), across, down, 128, halves );
				if ( sheet is null ) return result;
				var rgba = sheet.Cut( frame );
				// Two-half sheets hold light from each side in their colour channels, not colour: the emitter colours them.
				if ( halves == 2 )
					for ( int i = 0; i < rgba.Length; i += 4 )
						rgba[i] = rgba[i + 1] = rgba[i + 2] = (byte)((rgba[i] + rgba[i + 1] + rgba[i + 2]) / 3);
				// Block compression leaves the sheets' clear parts a few 255ths from clear: Frostbite clips that (CullThreshold), so it's taken off the alpha here.
				const int floor = 12;
				for ( int i = 0; i < rgba.Length; i += 4 )
				{
					int a = Math.Max( 0, rgba[i + 3] - floor ) * 255 / (255 - floor);
					rgba[i + 3] = (byte)a;
					for ( int c = 0; c < 3; c++ ) rgba[i + c] = (byte)(rgba[i + c] * a / 255);
				}
				var texture = Texture.Create( sheet.FrameWidth, sheet.FrameHeight ).WithName( $"{atlas}_{frame}" ).WithData( rgba ).WithMips().Finish();
				Frames[key] = texture;
				result[k] = texture;
			}
		}
		catch ( Exception e )
		{
			Log.Trace( $"atlas {atlas}: {e.Message}" );
		}
		return result;
	}

	internal sealed record SheetTexture( Texture Texture, int Across, int Down, float Span, bool OpaqueAlpha = false );

	// A whole sheet as one texture with straight alpha, for FrostbiteParticles to cut frames from; a texture that isn't a
	// sheet is one frame.
	static SheetTexture SheetOf( FrostbiteGameMount mount, string atlas )
	{
		if ( atlas is null || mount.Database is not { } db ) return null;
		var cached = Sheets.GetOrAdd( (mount.Ident, atlas), _ =>
		{
			try
			{
				if ( !db.Res.TryGetValue( atlas, out var res ) ) return null;
				if ( res.ResType != AtlasTexture.ResType ) return mount.LoadTexture( atlas ) is { } plain ? new SheetTexture( plain, 1, 1, 1 ) : null;
				if ( AtlasTexture.Read( db.GetResData( res ) ) is not { } atlasTexture ) return null;
				var (across, down, halves) = Grids.GetOrAdd( (mount.Ident, atlas), _ => GridOf( db, atlas, atlasTexture ) );
				if ( atlasTexture.Decode( db.GetChunkData( atlasTexture.ChunkId ), across, down, 128, halves ) is not { } sheet ) return null;
				var rgba = sheet.Rgba;
				bool opaqueAlpha = true;
				for ( int i = 0; i < rgba.Length; i += 4 )
				{
					// Two-half sheets hold light from each side in their colour channels, not colour: the emitter colours them.
					if ( halves == 2 ) rgba[i] = rgba[i + 1] = rgba[i + 2] = (byte)((rgba[i] + rgba[i + 1] + rgba[i + 2]) / 3);
					// Block compression leaves the clear parts a few 255ths from clear: Frostbite clips that (CullThreshold).
					byte a = (byte)(Math.Max( 0, rgba[i + 3] - AlphaFloor ) * 255 / (255 - AlphaFloor));
					rgba[i + 3] = a;
					if ( a < 250 ) opaqueAlpha = false;
				}
				int height = rgba.Length / 4 / sheet.Width;
				var texture = Texture.Create( sheet.Width, height ).WithName( atlas ).WithData( rgba ).WithMips().Finish();
				return new SheetTexture( texture, across, down, (float)(sheet.FrameWidth * across) / sheet.Width, opaqueAlpha );
			}
			catch ( Exception e )
			{
				Log.Trace( $"atlas {atlas}: {e.Message}" );
				return null;
			}
		} );
		return cached?.Texture is { IsValid: true } ? cached : null;
	}

	const int AlphaFloor = 12;

	// The sheet's frame grid: from its asset where the game states it there, else from its name.
	static (int Across, int Down, int Halves) GridOf( Frostbite.AssetDatabase db, string atlas, AtlasTexture sheet )
	{
		var (across, down) = sheet.Layout( atlas );
		if ( db.Conventions.AtlasLayoutFromAsset && db.GetPartition( atlas )?.Root is { } asset
			&& asset.Get( "AnimationColumnCount", 0 ) is > 0 and var columns && asset.Get( "AnimationFrameCount", 0 ) is > 0 and var count )
			return (columns, (count + columns - 1) / columns, asset.Get( "LeftRightTiles", false ) ? 2 : 1);
		return (across, down, 1);
	}

}
