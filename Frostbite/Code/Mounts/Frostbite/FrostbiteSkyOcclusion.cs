using System;
using System.Linq;
using System.Threading.Tasks;
using Sandbox.Rendering;

namespace FrostbiteMounts;

/// <summary>
/// Shades a level's ambient light by how much sky each surface sees. When play starts it draws the play area's depth from
/// straight above and from a ring of slanted directions, and hands those maps to the level's shaders, which take a
/// surface's sky light away for every direction something stands over it in./// </summary>
public sealed class FrostbiteSkyOcclusion : Component
{
	/// <summary>
	/// Where the level is played: the maps cover it, and the sky light reaches everything past it.
	/// </summary>
	[Property] public BBox Area { get; set; }

	// Texels along a map's longer side.
	const int Resolution = 2048;

	// How far above the play area, in inches, geometry still stands between it and the sky; and how far below it surfaces are shaded.
	const float Above = 10000;
	const float Below = 3000;

	// The slanted directions' height above the horizon, in degrees, and how many go round.
	const float Elevation = 50;
	const int Around = 4;

	// The shaders read this many maps.
	public const int Maps = 1 + Around;

	// The engine draws a view's depth into [DepthFloor, 1], reversed: 1 at the near plane, DepthFloor at the far one,
	// and below it wherever nothing was drawn.
	const float DepthFloor = 0.02f;

	// What a map holds where nothing stands over the play area.
	const float Open = 1e9f;

	Texture[] _maps;

	protected override void OnStart() => Redraw();

	bool _drawing, _again;

	/// <summary>Draws the maps, over again if more of the level has come in since.</summary>
	internal void Redraw()
	{
		if ( Area.Size.x <= 0 || Area.Size.y <= 0 ) return;
		if ( _drawing ) _again = true;
		else _ = Build();
	}

	protected override void OnDestroy()
	{
		Scene?.RenderAttributes.Set( "FrostbiteSkyOcclusion", 0f );
		Release( _maps );
		_maps = null;
	}

	static void Release( Texture[] maps )
	{
		if ( maps is null ) return;
		foreach ( var map in maps ) map?.Dispose();
	}

	async Task Build()
	{
		_drawing = true;
		var maps = new Texture[Maps];
		double spent = 0;
		var holder = new GameObject( Scene, false, "Sky Occlusion Camera" ) { Flags = GameObjectFlags.NotSaved | GameObjectFlags.Hidden };
		try
		{
			var camera = holder.Components.Create<CameraComponent>( false );
			camera.IsMainCamera = false;
			camera.Orthographic = true;

			for ( int i = 0; i < Maps; i++ )
			{
				// The level's renderers are all in place once the first frame has drawn. Then one a frame: each is drawn and
				// read back while the game waits.
				await Task.Frame();
				if ( !IsValid ) return;
				var started = DateTime.UtcNow;
				var toSky = i == 0 ? Vector3.Up : Rotation.FromYaw( 45 + 360f * (i - 1) / Around ) * (Rotation.FromPitch( -Elevation ) * Vector3.Forward);
				holder.Enabled = true;
				// All of the level, whatever the player's camera is far from.
				int map = i;
				if ( Components.Get<FrostbiteLods>() is { } lods ) lods.WithAllShown( () => maps[map] = Draw( camera, toSky, map ) );
				else maps[map] = Draw( camera, toSky, map );
				holder.Enabled = false;
				spent += (DateTime.UtcNow - started).TotalMilliseconds;
			}
			(maps, _maps) = (_maps, maps);
		}
		finally
		{
			// Those they take the place of, or what there is of them if the level has gone.
			Release( maps );
			if ( holder.IsValid() ) holder.Destroy();
			_drawing = false;
		}

		Scene.RenderAttributes.Set( "FrostbiteSkyOcclusion", 1f );
		Log.Info( $"Frostbite: sky occlusion for {Area.Size.x / 39.37f:0} x {Area.Size.y / 39.37f:0} m in {spent:0} ms" );
		if ( !_again ) return;
		_again = false;
		_ = Build();
	}

	// Draws the play area's depth as seen looking down from toSky, and hands the shaders a map of how far along it, from a
	// plane past the play area, the first thing stands.
	Texture Draw( CameraComponent camera, Vector3 toSky, int index )
	{
		var look = Rotation.LookAt( -toSky, MathF.Abs( toSky.z ) > 0.99f ? Vector3.Forward : Vector3.Up );
		var right = look.Right;
		var up = look.Up;

		// The play area, from below it to what can stand over it, seen along the view.
		var box = new BBox( Area.Mins.WithZ( Area.Mins.z - Below ), Area.Maxs.WithZ( Area.Maxs.z + Above ) );
		var corners = box.Corners.ToArray();
		float minX = corners.Min( c => Vector3.Dot( c, right ) ), maxX = corners.Max( c => Vector3.Dot( c, right ) );
		float minY = corners.Min( c => Vector3.Dot( c, up ) ), maxY = corners.Max( c => Vector3.Dot( c, up ) );
		float nearest = corners.Max( c => Vector3.Dot( c, toSky ) ), farthest = corners.Min( c => Vector3.Dot( c, toSky ) );

		float width = maxX - minX, height = maxY - minY;
		int w = width >= height ? Resolution : Math.Max( 64, (int)(Resolution * width / height) );
		int h = height >= width ? Resolution : Math.Max( 64, (int)(Resolution * height / width) );
		// The view's sides follow the texels, so a texel is as wide as it is high.
		width = height * w / h;
		if ( width < maxX - minX ) { width = maxX - minX; height = width * h / w; }

		const float standoff = 100;
		var origin = right * ((minX + maxX) / 2) + up * ((minY + maxY) / 2) + toSky * (nearest + standoff);
		camera.WorldPosition = origin;
		camera.WorldRotation = look;
		camera.OrthographicHeight = height;
		camera.ZNear = standoff;
		camera.ZFar = standoff + (nearest - farthest);

		using var color = Texture.CreateRenderTarget().WithSize( w, h ).WithFormat( ImageFormat.RGBA8888 ).Create( "sky occlusion colour", true, default, 0 );
		using var depth = Texture.CreateRenderTarget().WithSize( w, h ).WithDepthFormat().Create( "sky occlusion depth", true, default, 0 );
		camera.RenderToTexture( color, depth, new ViewSetup { EnablePostprocessing = false, EnableUI = false, EnableDebugOverlays = false } );

		var stored = new float[w * h];
		depth.GetPixels<float>( (0, 0, w, h), 0, 0, stored.AsSpan(), ImageFormat.R32F, (w, h) );
		float range = camera.ZFar - camera.ZNear;
		for ( int i = 0; i < stored.Length; i++ )
		{
			float d = stored[i];
			stored[i] = d <= DepthFloor ? Open : camera.ZNear + (1 - (d - DepthFloor) / (1 - DepthFloor)) * range;
		}

		var map = Texture.Create( w, h, ImageFormat.R32F ).WithData( stored ).Finish();

		// A surface's place in the map, and its distance from the camera along the view, each as a dot with (position, 1).
		Scene.RenderAttributes.Set( $"FrostbiteSkyOcclusion{index}", map );
		Scene.RenderAttributes.Set( $"FrostbiteSkyOcclusionU{index}", Plane( right / width, origin, 0.5f ) );
		Scene.RenderAttributes.Set( $"FrostbiteSkyOcclusionV{index}", Plane( -up / height, origin, 0.5f ) );
		Scene.RenderAttributes.Set( $"FrostbiteSkyOcclusionD{index}", Plane( -toSky, origin, 0 ) );
		return map;
	}

	// The affine function dot( axis, p - origin ) + offset, as a dot of ( axis, w ) with ( p, 1 ).
	static Vector4 Plane( Vector3 axis, Vector3 origin, float offset ) => new( axis.x, axis.y, axis.z, offset - Vector3.Dot( axis, origin ) );
}
