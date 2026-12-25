using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace FrostbiteMounts;

/// <summary>
/// A level's water body.
/// </summary>
public sealed class FrostbiteWater : Component
{
	public const string ShaderPath = "shaders/frostbite/frostbite_water.shader";
	const string StockMaterial = "materials/water/blue.water.vmat";

	[Property, Group( "Colour" )] public Color DeepColor { get; set; } = new( 0.012f, 0.075f, 0.1f );
	[Property, Group( "Colour" )] public Color ShallowColor { get; set; } = new( 0.035f, 0.3f, 0.29f );
	/// <summary>
	/// The water's colour looking down through it, which the body fogs the ground under it with.
	/// </summary>
	[Property, Group( "Colour" )] public Color FogColor { get; set; } = new( 0.02f, 0.15f, 0.17f );
	[Property, Group( "Colour" ), Range( 0, 1 )] public float DeepOpacity { get; set; } = 0.8f;
	[Property, Group( "Colour" ), Range( 0, 1 )] public float ShallowOpacity { get; set; } = 0.1f;
	/// <summary>
	/// How deep the water is, in inches, before it takes the deep colour.
	/// </summary>
	[Property, Group( "Colour" )] public float ShallowDepth { get; set; } = 250;
	[Property, Group( "Foam" )] public float ShoreFoamWidth { get; set; } = 40;
	[Property, Group( "Foam" ), Range( 0, 2 )] public float ShoreFoam { get; set; } = 1;
	[Property, Group( "Foam" ), Range( 0, 2 )] public float CrestFoam { get; set; } = 1;
	[Property, Group( "Foam" )] public float FoamScale { get; set; } = 70;

	// Texels along the baked shore's longer side.
	const int Resolution = 1024;
	// How deep the bake looks, in inches: deeper counts as open water.
	const float MaxDepth = 1500;

	WaterBody _body;
	Material _material;
	Texture _shore;
	Vector4 _shoreRect;
	TimeSince _checked = 1;
	ModelRenderer _surface;
	const int RaysX = 32, RaysY = 18;
	// How long (seconds) the surface stays drawn after a ray last saw it.
	const float SeenHold = 0.5f;
	TimeSince _seen;
	int _seenRay = -1;

	// The share of the screen the water covers. Over PlanarOver it reflects planar, under PlanarUnder it goes back to screen space.
	public float Coverage { get; private set; }
	const float PlanarOver = 0.25f, PlanarUnder = 0.15f;
	const int CoverageSlices = 4;
	int _slice, _counted;

	protected override void OnStart()
	{
		_body = GameObject.Components.Get<WaterBody>();
		if ( _body is null ) return;
		_material = Material.Create( "frostbite_water", ShaderPath );
		if ( Material.Load( StockMaterial ) is { IsError: false } stock )
		{
			foreach ( var texture in new[] { "g_tDetailNormal", "g_tCaustics" } )
				if ( stock.GetTexture( texture ) is { } t ) _material.Set( texture, t );
			// The body takes only the stock shader.
			_body.Material = stock.CreateCopy();
		}
		ApplyLook();
		Apply();
		_ = Bake();
	}

	protected override void OnValidate() => ApplyLook();

	void ApplyLook()
	{
		if ( _material is null ) return;
		if ( _body.Material is { } own && own.ResourcePath != StockMaterial )
		{
			own.Set( "WaterFogColor", FogColor );
			own.Set( "UndersideColor", FogColor );
		}
		_material.Set( "WaterFogColor", FogColor );
		_material.Set( "UndersideColor", FogColor );
		_material.Set( "SurfaceColor", DeepColor );
		_material.Set( "Opacity", DeepOpacity );
		_material.Set( "ShallowColor", ShallowColor );
		_material.Set( "ShallowOpacity", ShallowOpacity );
		_material.Set( "ShallowDepth", ShallowDepth );
		_material.Set( "ShoreFoamWidth", ShoreFoamWidth );
		_material.Set( "ShoreFoamStrength", ShoreFoam );
		_material.Set( "CrestFoamStrength", CrestFoam );
		_material.Set( "FoamScale", FoamScale );
	}

	protected override void OnFixedUpdate()
	{
		// The body may build its volume and surface after this starts, so they're looked at now and then.
		if ( _checked < 1 ) return;
		_checked = 0;
		Apply();
	}

	protected override void OnUpdate()
	{
		// An ocean fills the view, and its waves would need the plane test to allow for them.
		if ( _body is null || _body.Ocean || _surface is not { IsValid: true } ) return;
		if ( Seen() ) _seen = 0;
		bool draw = _seen < SeenHold;
		if ( _surface.Enabled != draw ) _surface.Enabled = draw;

		var reflections = Coverage >= PlanarOver ? WaterBody.ReflectionType.Planar
			: Coverage <= PlanarUnder ? WaterBody.ReflectionType.ScreenSpace : _body.Reflections;
		if ( _body.Reflections != reflections ) _body.Reflections = reflections;
	}

	// Whether the camera sees any of the water: a grid of rays through the screen, each crossing the surface inside the footprint with nothing in the way.
	bool Seen()
	{
		var camera = Scene.Camera;
		if ( camera is null ) return true;
		var transform = _body.WorldTransform.WithScale( 1 );
		var up = transform.Rotation.Up;
		float height = Vector3.Dot( camera.WorldPosition - transform.Position, up );
		// Under the surface it's left drawn.
		if ( height <= 0 ) return true;

		var half = _body.Size / 2;
		float far = camera.ZFar;
		bool Along( int i )
		{
			var pixel = new Vector2( (i % RaysX + 0.5f) / RaysX * Screen.Width, (i / RaysX + 0.5f) / RaysY * Screen.Height );
			var ray = camera.ScreenPixelToRay( pixel );
			float down = -Vector3.Dot( ray.Forward, up );
			if ( down <= 1e-4f ) return false;
			float distance = Vector3.Dot( ray.Position - transform.Position, up ) / down;
			if ( distance <= 0 || distance > far ) return false;
			var crossing = ray.Position + ray.Forward * distance;
			var local = transform.PointToLocal( crossing );
			if ( MathF.Abs( local.x ) > half.x || MathF.Abs( local.y ) > half.y ) return false;
			return !Scene.Trace.Ray( ray.Position, crossing ).IgnoreDynamic().WithoutTags( "water", "glass", "player" ).Run().Hit;
		}

		int slice = _slice++ % CoverageSlices;
		bool seen = false;
		for ( int i = slice; i < RaysX * RaysY; i += CoverageSlices )
			if ( Along( i ) )
			{
				_counted++;
				_seenRay = i;
				seen = true;
			}
		if ( slice == CoverageSlices - 1 )
		{
			Coverage = (float)_counted / (RaysX * RaysY);
			_counted = 0;
		}
		if ( seen ) return true;

		if ( _seenRay >= 0 && Along( _seenRay ) ) return true;
		for ( int i = 0; i < RaysX * RaysY; i++ )
			if ( i % CoverageSlices != slice && i != _seenRay && Along( i ) )
			{
				_seenRay = i;
				return true;
			}
		_seenRay = -1;
		return false;
	}

	void Apply()
	{
		foreach ( var collider in GameObject.Components.GetAll<Collider>( FindMode.EverythingInSelfAndDescendants ) )
			if ( !collider.Static ) collider.Static = true;
		_surface = GameObject.Components.GetAll<ModelRenderer>( FindMode.EverythingInDescendants )
			.FirstOrDefault( r => r.GameObject.Name == "Water surface" );
		if ( _material is null ) return;
		foreach ( var renderer in GameObject.Components.GetAll<ModelRenderer>( FindMode.EverythingInDescendants ) )
		{
			if ( renderer.GameObject.Name != "Water surface" ) continue;
			if ( renderer.MaterialOverride != _material ) renderer.MaterialOverride = _material;
			renderer.Attributes.Set( "FrostbiteHasShore", _shore is not null );
			if ( _shore is not null )
			{
				renderer.Attributes.Set( "FrostbiteShoreDepth", _shore );
				renderer.Attributes.Set( "FrostbiteShoreRect", _shoreRect );
			}
		}
	}

	// Milliseconds a frame spent looking for the ground under it.
	const double BakeBudget = 4;

	// Bakes the water's depth near land: a coarse pass finds where it's shallow, and a fine one covers just that.
	async Task Bake()
	{
		var half = _body.Size / 2;
		// An ocean reaches past its size; the level is what matters.
		var (coarse, _) = await Sample( -half, _body.Size, 192, 192 );
		float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
		float wetMinX = float.MaxValue, wetMinY = float.MaxValue, wetMaxX = float.MinValue, wetMaxY = float.MinValue;
		float cellX = _body.Size.x / 192, cellY = _body.Size.y / 192;
		for ( int y = 0; y < 192; y++ )
			for ( int x = 0; x < 192; x++ )
			{
				float depth = coarse[y * 192 + x];
				float px = -half.x + (x + 0.5f) * cellX, py = -half.y + (y + 0.5f) * cellY;
				if ( depth > 0 )
				{
					wetMinX = MathF.Min( wetMinX, px ); wetMaxX = MathF.Max( wetMaxX, px );
					wetMinY = MathF.Min( wetMinY, py ); wetMaxY = MathF.Max( wetMaxY, py );
				}
				if ( depth >= MaxDepth ) continue;
				minX = MathF.Min( minX, px ); maxX = MathF.Max( maxX, px );
				minY = MathF.Min( minY, py ); maxY = MathF.Max( maxY, py );
			}

		// Shrink the body to where its water stands above the ground: it renders the scene again for its refraction whenever any of it is in view.
		if ( !_body.Ocean && wetMinX <= wetMaxX )
		{
			var wetMin = new Vector2( MathF.Max( wetMinX - cellX, -half.x ), MathF.Max( wetMinY - cellY, -half.y ) );
			var wetMax = new Vector2( MathF.Min( wetMaxX + cellX, half.x ), MathF.Min( wetMaxY + cellY, half.y ) );
			var centre = (wetMin + wetMax) / 2;
			if ( wetMax.x - wetMin.x < _body.Size.x * 0.95f || wetMax.y - wetMin.y < _body.Size.y * 0.95f )
			{
				WorldPosition = WorldTransform.WithScale( 1 ).PointToWorld( new Vector3( centre.x, centre.y, 0 ) );
				_body.Size = wetMax - wetMin;
				Log.Info( $"{GameObject.Name}: water drawn over {_body.Size.x / 39.37f:0} x {_body.Size.y / 39.37f:0} m of its box" );
				minX -= centre.x; maxX -= centre.x;
				minY -= centre.y; maxY -= centre.y;
			}
		}
		if ( minX > maxX ) return;

		var min = new Vector2( minX - cellX, minY - cellY );
		var size = new Vector2( maxX - minX + cellX * 2, maxY - minY + cellY * 2 );
		float texel = MathF.Max( size.x, size.y ) / Resolution;
		int w = Math.Clamp( (int)MathF.Ceiling( size.x / texel ), 2, Resolution );
		int h = Math.Clamp( (int)MathF.Ceiling( size.y / texel ), 2, Resolution );
		var (depths, hits) = await Sample( min, size, w, h );
		if ( hits == 0 ) return;

		_shore = Texture.Create( w, h, ImageFormat.R32F ).WithData( depths ).Finish();
		_shoreRect = new Vector4( min.x, min.y, 1 / size.x, 1 / size.y );
		Log.Info( $"{GameObject.Name}: shore baked {w}x{h} at {texel / 39.37f:0.0} m a texel" );
		Apply();
	}

	// The water's depth in inches over a rectangle of its own plane (x forward, y left). Below zero is land; MaxDepth is open water.
	async Task<(float[] Depths, int Hits)> Sample( Vector2 min, Vector2 size, int w, int h )
	{
		var spent = Stopwatch.StartNew();
		var depths = new float[w * h];
		var transform = _body.WorldTransform.WithScale( 1 );
		var up = transform.Rotation.Up;
		int hits = 0;
		for ( int y = 0; y < h; y++ )
		{
			if ( spent.Elapsed.TotalMilliseconds > BakeBudget )
			{
				await Task.Frame();
				spent.Restart();
			}
			for ( int x = 0; x < w; x++ )
			{
				var local = new Vector3( min.x + (x + 0.5f) * size.x / w, min.y + (y + 0.5f) * size.y / h, 0 );
				var surface = transform.PointToWorld( local );
				float depth = MaxDepth;
				// Traced from just above the waves, so piers and roofs over it don't count.
				var under = Scene.Trace.Ray( surface + up * 30, surface - up * MaxDepth ).IgnoreDynamic().WithoutTags( "water" ).Run();
				if ( under.Hit && !under.StartedSolid )
					depth = Vector3.Dot( surface - under.HitPosition, up );
				else
				{
					// Nothing below: open water or a start inside land, which a trace from high above tells apart.
					var over = Scene.Trace.Ray( surface + up * 20000, surface ).IgnoreDynamic().WithoutTags( "water" ).Run();
					if ( over.Hit ) depth = -Vector3.Dot( over.HitPosition - surface, up );
				}
				depths[y * w + x] = depth;
				if ( depth < MaxDepth ) hits++;
			}
		}
		return (depths, hits);
	}
}
