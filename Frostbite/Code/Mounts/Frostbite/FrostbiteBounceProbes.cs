using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace FrostbiteMounts;

/// <summary>
/// Lights what's under cover in a level with the light bounced in from round it. When play starts it finds the floors
/// under roofs through the level's collision and, over a grid of probes standing on them, casts rays through it: a ray
/// that gets out brings in the sky, and one that lands on something the sun reaches brings in the sunlight that thing
/// sends back. The level's shaders take their indirect light from the probes where there are any.
/// </summary>
public sealed class FrostbiteBounceProbes : Component
{
	/// <summary>
	/// Where the level is played: the probes cover it.
	/// </summary>
	[Property] public BBox Area { get; set; }

	/// <summary>
	/// The sky's panorama, from the zenith at its top to the horizon at PanoramaRows' end: what a ray that gets out sees,
	/// by how high it looks, in place of the sun's sky colour. Unset, the sky is the sun's sky colour all round.
	/// </summary>
	[Property] public Texture Panorama { get; set; }
	[Property] public Vector2 PanoramaRows { get; set; } = new( 0, 1 );
	[Property] public float PanoramaBrightness { get; set; } = 1;

	// Inches between probes across, and up.
	const float Spacing = 200;
	const float Storey = 160;

	// The most cells the probe grid has.
	const float MaxCells = 4_000_000;

	// Rays a probe casts, and how far, in inches, one goes before it counts as reaching the sky.
	const int Rays = 64;
	const float Reach = 6000;

	// How far above the play area, in inches, the floors under it are looked for from.
	const float Above = 10000;

	// What a surface that's hit sends back of the light that reaches it, the same for everything.
	const float Albedo = 0.35f;

	// A probe that sees the inside of things in this many of its rays stands in a wall and is left out.
	const float InsideShare = 0.2f;

	// How long, in milliseconds, a frame spends on probes.
	const double FrameBudget = 6;

	// The probes are drawn on with what's done so far this often, in frames.
	const int UploadEvery = 30;

	Texture[] _textures;
	byte[] _staging;

	protected override void OnStart()
	{
		if ( Area.Size.x <= 0 || Area.Size.y <= 0 ) return;
		_ = Build();
	}

	protected override void OnDestroy()
	{
		Scene?.RenderAttributes.Set( "FrostbiteBounce", 0f );
		if ( _textures is null ) return;
		foreach ( var t in _textures ) t?.Dispose();
		_textures = null;
	}

	async Task Build()
	{
		// Probes trace the level, so they wait for its colliders.
		do await Task.Frame();
		while ( IsValid && !FrostbiteColliders.Ready( Scene ) );
		if ( !IsValid ) return;

		var sun = Scene.GetAllComponents<DirectionalLight>().FirstOrDefault( l => l.Active );
		var sunColor = sun is null ? Vector3.Zero : new Vector3( sun.LightColor.r, sun.LightColor.g, sun.LightColor.b );
		var toSun = sun is null ? Vector3.Up : -sun.WorldRotation.Forward;
		var sky = sun is null ? new Vector3( 0.2f ) : new Vector3( sun.SkyColor.r, sun.SkyColor.g, sun.SkyColor.b );
		var skyRows = Panorama is { IsValid: true } ? FrostbiteSkyLight.ReadRows( Panorama, PanoramaRows, PanoramaBrightness ) : null;
		if ( skyRows is not null ) sky = FrostbiteSkyLight.Irradiance( skyRows );

		// A wide play area spaces its probes further apart, to keep the grid to MaxCells.
		float gridCells = MathF.Ceiling( Area.Size.x / Spacing ) * MathF.Ceiling( Area.Size.y / Spacing ) * MathF.Ceiling( Area.Size.z / Storey );
		float widen = gridCells > MaxCells ? MathF.Cbrt( gridCells / MaxCells ) : 1;
		float spacing = Spacing * widen, storey = Storey * widen;
		int nx = Math.Max( 1, (int)MathF.Ceiling( Area.Size.x / spacing ) );
		int ny = Math.Max( 1, (int)MathF.Ceiling( Area.Size.y / spacing ) );
		int nz = Math.Max( 1, (int)MathF.Ceiling( Area.Size.z / storey ) );
		var origin = Area.Mins;
		Vector3 CellCentre( int x, int y, int z ) => origin + new Vector3( (x + 0.5f) * spacing, (y + 0.5f) * spacing, (z + 0.5f) * storey );

		var started = Stopwatch.StartNew();
		var frame = Stopwatch.StartNew();
		async Task Yield()
		{
			if ( frame.Elapsed.TotalMilliseconds < FrameBudget ) return;
			await Task.Frame();
			frame.Restart();
		}

		// The cells over floors with something above them: a probe stands in each, and in the one above while it's still under cover.
		var cells = new List<int>();
		var hits = new List<(float Z, bool Floor)>();
		for ( int y = 0; y < ny; y++ )
			for ( int x = 0; x < nx; x++ )
			{
				var column = CellCentre( x, y, 0 );
				Floors( column.WithZ( Area.Maxs.z + Above ), Area.Mins.z, hits );
				for ( int i = 1; i < hits.Count; i++ )
				{
					if ( !hits[i].Floor ) continue;
					float ceiling = hits[i - 1].Z;
					for ( float z = hits[i].Z + 60; z < MathF.Min( ceiling - 20, hits[i].Z + 60 + storey * 1.5f ); z += storey )
					{
						int cz = (int)((z - origin.z) / storey);
						if ( cz < 0 || cz >= nz ) continue;
						int cell = (cz * ny + y) * nx + x;
						if ( cells.Count == 0 || cells[^1] != cell ) cells.Add( cell );
					}
				}
				await Yield();
				if ( !IsValid ) return;
			}

		var directions = Sphere( Rays );
		var data = new float[4][];
		for ( int t = 0; t < 4; t++ ) data[t] = new float[nx * ny * nz * 4];
		_textures = new Texture[4];

		var size = new Vector3( nx * spacing, ny * spacing, nz * storey );
		Scene.RenderAttributes.Set( "FrostbiteBounceMins", new Vector4( origin, 0 ) );
		Scene.RenderAttributes.Set( "FrostbiteBounceInvSize", new Vector4( 1 / size.x, 1 / size.y, 1 / size.z, 0 ) );

		int lit = 0, framesSinceUpload = 0;
		var radiance = new Vector3[Rays];
		foreach ( int cell in cells )
		{
			int x = cell % nx, y = cell / nx % ny, z = cell / (nx * ny);
			var at = CellCentre( x, y, z );
			if ( Probe( at, directions, radiance, sunColor, toSun, sky, skyRows ) )
			{
				// Irradiance facing n, in the engine's units (a uniform sky of s gives s): the mean of what comes in,
				// and twice the mean of it along each axis.
				var mean = Vector3.Zero;
				Vector3 alongX = default, alongY = default, alongZ = default;
				for ( int r = 0; r < Rays; r++ )
				{
					mean += radiance[r];
					alongX += radiance[r] * directions[r].x;
					alongY += radiance[r] * directions[r].y;
					alongZ += radiance[r] * directions[r].z;
				}
				mean /= Rays;
				float twice = 2f / Rays;
				int i = cell * 4;
				Put( data[0], i, mean, 1 );
				Put( data[1], i, new Vector3( alongX.x, alongY.x, alongZ.x ) * twice, 0 );
				Put( data[2], i, new Vector3( alongX.y, alongY.y, alongZ.y ) * twice, 0 );
				Put( data[3], i, new Vector3( alongX.z, alongY.z, alongZ.z ) * twice, 0 );
				lit++;
			}

			if ( frame.Elapsed.TotalMilliseconds >= FrameBudget )
			{
				if ( ++framesSinceUpload >= UploadEvery ) { Upload( data, nx, ny, nz ); framesSinceUpload = 0; }
				await Task.Frame();
				frame.Restart();
				if ( !IsValid ) return;
			}
		}

		Upload( data, nx, ny, nz );
		Log.Info( $"Frostbite: {lit} bounce probes of {cells.Count} under cover ({nx} x {ny} x {nz} grid) in {started.Elapsed.TotalSeconds:0.0} s" );
	}

	void Upload( float[][] data, int nx, int ny, int nz )
	{
		_staging ??= new byte[data[0].Length * sizeof( float )];
		for ( int t = 0; t < 4; t++ )
		{
			Buffer.BlockCopy( data[t], 0, _staging, 0, _staging.Length );
			if ( _textures[t] is null )
			{
				_textures[t] = Texture.CreateVolume( nx, ny, nz, ImageFormat.RGBA32323232F ).WithData( _staging ).Finish();
				Scene.RenderAttributes.Set( $"FrostbiteBounce{t}", _textures[t] );
			}
			else _textures[t].Update3D( _staging, 0, 0, 0, nx, ny, nz );
		}
		Scene.RenderAttributes.Set( "FrostbiteBounce", 1f );
	}

	static void Put( float[] data, int i, Vector3 v, float w )
	{
		data[i] = v.x; data[i + 1] = v.y; data[i + 2] = v.z; data[i + 3] = w;
	}

	// The surfaces straight down a column, top first, each marked as a floor where it faces up.
	void Floors( Vector3 from, float bottom, List<(float Z, bool Floor)> hits )
	{
		hits.Clear();
		var start = from;
		for ( int guard = 0; guard < 32 && start.z > bottom; guard++ )
		{
			var tr = Scene.Trace.Ray( start, start.WithZ( bottom ) ).IgnoreDynamic().Run();
			if ( !tr.Hit ) break;
			hits.Add( (tr.HitPosition.z, tr.Normal.z > 0.5f) );
			start = tr.HitPosition.WithZ( tr.HitPosition.z - 2 );
		}
	}

	// What comes in at a probe along each direction: the sky where a ray gets out, and where it lands, what the surface
	// sends back of the sun on it and of the sky as much as the probe itself sees. False where the probe stands in something.
	bool Probe( Vector3 at, Vector3[] directions, Vector3[] radiance, Vector3 sunColor, Vector3 toSun, Vector3 sky, Vector3[] skyRows )
	{
		int escaped = 0, inside = 0;
		var landed = new (Vector3 Position, Vector3 Normal)[directions.Length];
		var hit = new bool[directions.Length];
		for ( int r = 0; r < directions.Length; r++ )
		{
			var tr = Scene.Trace.Ray( at, at + directions[r] * Reach ).IgnoreDynamic().Run();
			if ( tr.StartedSolid ) return false;
			if ( !tr.Hit ) { escaped++; continue; }
			if ( Vector3.Dot( tr.Normal, directions[r] ) > 0 ) inside++;
			hit[r] = true;
			landed[r] = (tr.HitPosition, tr.Normal);
		}
		if ( inside > InsideShare * directions.Length ) return false;

		float skyShare = (float)escaped / directions.Length;
		for ( int r = 0; r < directions.Length; r++ )
		{
			if ( !hit[r] ) { radiance[r] = skyRows is null ? sky : FrostbiteSkyLight.Toward( skyRows, directions[r] ); continue; }
			var (position, normal) = landed[r];
			var light = sky * skyShare;
			float facing = Vector3.Dot( normal, toSun );
			if ( facing > 0 )
			{
				var from = position + normal * 2;
				if ( !Scene.Trace.Ray( from, from + toSun * Reach * 4 ).IgnoreDynamic().Run().Hit ) light += sunColor * facing;
			}
			radiance[r] = light * Albedo;
		}
		return true;
	}

	// Directions spread evenly over the sphere.
	static Vector3[] Sphere( int count )
	{
		var dirs = new Vector3[count];
		float golden = MathF.PI * (3 - MathF.Sqrt( 5 ));
		for ( int i = 0; i < count; i++ )
		{
			float z = 1 - (i + 0.5f) * 2 / count;
			float r = MathF.Sqrt( 1 - z * z );
			dirs[i] = new Vector3( MathF.Cos( golden * i ) * r, MathF.Sin( golden * i ) * r, z );
		}
		return dirs;
	}
}
