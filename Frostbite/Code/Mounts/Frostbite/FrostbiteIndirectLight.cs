using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace FrostbiteMounts;

/// <summary>
/// A level's indirect light, worked out while it's played (dynamic diffuse global illumination): light probes look round
/// themselves through the level's collision, a few every frame, and everything drawn takes its ambient light from those near
/// it. A ray that gets out brings in the sky; one that lands brings back the sun and the lamps on what it hits, and the light
/// the probes there already have, so light goes on bouncing. One coarse grid covers the play area, and a fine one goes with the camera.
/// </summary>
public sealed class FrostbiteIndirectLight : Component
{
	/// <summary>
	/// Where the level is played: the coarse grid covers it.
	/// </summary>
	[Property] public BBox Area { get; set; }

	/// <summary>
	/// The sky's light by elevation, from straight up to the horizon. Empty, it's the sun's sky colour all round.
	/// </summary>
	[Property] public List<Vector3> Sky { get; set; } = new();

	/// <summary>
	/// What a ray that gets out below the horizon sees, where the sky is known.
	/// </summary>
	[Property] public Vector3 Ground { get; set; }

	// The fine grid: probes along each axis, and inches between them.
	static readonly Vector3Int NearCounts = new( 24, 24, 12 );
	static readonly Vector3 NearSpacing = new( 160, 160, 120 );

	// The coarse grid: the most probes along each axis, and the least inches between them.
	static readonly Vector3Int FarCounts = new( 40, 40, 14 );
	static readonly Vector3 FarSpacing = new( 320, 320, 240 );

	// How far, in inches, a ray goes before it counts as reaching the sky.
	const float Reach = 8000;

	// What a surface whose colour isn't known sends back of the light that reaches it, and the least and most any does.
	const float DefaultAlbedo = 0.3f, LeastAlbedo = 0.03f, MostAlbedo = 0.7f;

	// A probe that sees the inside of things in this many of its rays stands in one.
	const float InsideShare = 0.25f;

	// Milliseconds a frame spends on probes while some have yet to look round, and after.
	const double FillingBudget = 3, SettledBudget = 1;

	// Threads that trace beside the main one. It waits for them, so nothing they trace changes meanwhile.
	const int Helpers = 4;

	// Seconds between looks at which lamps are lit, and where.
	const float LampsEvery = 0.5f;

	// Probes lined up at once.
	const int AtOnce = 1024;

	FrostbiteProbeGrid _far, _near;
	readonly List<(FrostbiteProbeGrid Grid, int Probe)> _queue = new();
	int _taken, _farCursor, _nearCursor;
	bool _settled, _filled, _failed;

	// The colour of what's hit, by object: looked up on the main thread for those the rays ask for.
	readonly ConcurrentDictionary<GameObject, Vector3> _albedo = new();
	readonly ConcurrentDictionary<GameObject, bool> _asked = new();
	readonly Dictionary<Texture, Vector3> _textureColor = new();

	/// <summary>
	/// Whether the level has no sun.
	/// </summary>
	[Property] public bool Sunless { get; set; }

	// What lights surfaces besides the sun and the lamps in a level without a sun: its glowing panels, which rays don't know
	// of, so its ambient light stands in for them.
	Vector3 _glow;

	Vector3 _sun, _toSun, _skyTint;
	Vector3? _firstSky;
	FrostbiteProbeLamps _lamps;
	TimeSince _sinceLamps;
	Stopwatch _started;

	protected override void OnDestroy()
	{
		_far?.Dispose();
		_near?.Dispose();
	}

	protected override void OnUpdate()
	{
		if ( _failed || Area.Size.x <= 0 || Area.Size.y <= 0 ) return;
		// Probes trace the level, so they wait for its colliders.
		if ( _far is null && !FrostbiteColliders.Ready( Scene ) ) return;

		ReadLights();
		if ( _far is null && !Start() ) return;
		FollowCamera();
		ColorAsked();
		Work();
		if ( _far.Shown ) _far.UploadNext();
		if ( _near.Shown ) _near.UploadNext();
	}

	bool Start()
	{
		_started = Stopwatch.StartNew();
		var (counts, spacing) = (new int[3], new Vector3());
		for ( int axis = 0; axis < 3; axis++ )
		{
			float size = Area.Size[axis];
			spacing[axis] = MathF.Max( FarSpacing[axis], size / (FarCounts[axis] - 2) );
			counts[axis] = Math.Clamp( (int)MathF.Ceiling( size / spacing[axis] ) + 2, 4, FarCounts[axis] );
		}
		_far = new FrostbiteProbeGrid( GameObject, "Indirect Light", new Vector3Int( counts[0], counts[1], counts[2] ), spacing, Cell( Area.Mins, spacing ), spacing.x * 2 );
		_near = new FrostbiteProbeGrid( GameObject, "Indirect Light Near", NearCounts, NearSpacing, NearOrigin(), NearSpacing.x );
		if ( _far.Fits && _near.Fits ) return true;

		_failed = true;
		Log.Warning( "Frostbite: the engine lays light probes out otherwise; the level keeps its flat ambient light" );
		_far.Dispose();
		_near.Dispose();
		return false;
	}

	void ReadLights()
	{
		var sun = Scene.GetAllComponents<DirectionalLight>().FirstOrDefault( l => l.Active );
		var (sunColor, skyColor) = Components.Get<FrostbiteWeather>()?.Outside ?? (sun?.LightColor ?? Color.Black, sun?.SkyColor ?? new Color( 0.2f ));
		_sun = new Vector3( sunColor.r, sunColor.g, sunColor.b );
		_toSun = sun is null ? Vector3.Up : -sun.WorldRotation.Forward;
		if ( _lamps is null || _sinceLamps > LampsEvery )
		{
			_lamps = new FrostbiteProbeLamps( Scene );
			_sinceLamps = 0;
		}
		var sky = new Vector3( skyColor.r, skyColor.g, skyColor.b );
		_glow = Sunless ? sky : Vector3.Zero;
		// The level's own sky follows the sun's sky colour as that changes, with the weather say.
		_firstSky ??= sky;
		_skyTint = Sky.Count == 0 ? sky : new Vector3( Ratio( sky.x, _firstSky.Value.x ), Ratio( sky.y, _firstSky.Value.y ), Ratio( sky.z, _firstSky.Value.z ) );
	}

	static float Ratio( float a, float b ) => b > 1e-5f ? a / b : 1;

	Vector3 SkyToward( Vector3 direction )
	{
		if ( Sky.Count == 0 ) return _skyTint;
		if ( direction.z < 0 ) return Ground * _skyTint;
		int row = (int)(MathF.Acos( Math.Clamp( direction.z, 0, 1 ) ) / (MathF.PI / 2) * Sky.Count);
		return Sky[Math.Min( row, Sky.Count - 1 )] * _skyTint;
	}

	static Vector3Int Cell( Vector3 at, Vector3 spacing ) => new( (int)MathF.Floor( at.x / spacing.x ), (int)MathF.Floor( at.y / spacing.y ), (int)MathF.Floor( at.z / spacing.z ) );

	Vector3Int NearOrigin() => Cell( Scene.Camera?.WorldPosition ?? Area.Center, NearSpacing ) - new Vector3Int( NearCounts.x / 2, NearCounts.y / 2, NearCounts.z / 2 );

	// The fine grid moves once the camera is a couple of probes off its middle.
	void FollowCamera()
	{
		var origin = NearOrigin();
		var off = origin - _near.Origin;
		if ( Math.Abs( off.x ) < 2 && Math.Abs( off.y ) < 2 && Math.Abs( off.z ) < 2 ) return;
		_near.Shift( origin );
		_queue.Clear();
		_taken = 0;
		if ( !_near.Shown ) return;
		_near.Guess( _far );
		_near.UploadAll();
	}

	void Work()
	{
		if ( _taken >= _queue.Count ) Refill();
		var batch = new Batch { Budget = _settled ? SettledBudget : FillingBudget, First = _taken };
		for ( int i = 0; i < Helpers; i++ ) _ = GameTask.RunInThreadAsync( () => Help( batch ) );
		Run( batch, new Scratch() );
		// Helpers that haven't begun don't any more; the others are each on their last probe.
		Interlocked.Exchange( ref batch.Closed, 1 );
		while ( Interlocked.CompareExchange( ref batch.Running, 0, 0 ) > 0 ) { }
		_taken = Math.Min( batch.First + batch.Next, _queue.Count );
	}

	// Which probes look round next: the coarse grid's and the fine one's that haven't yet, then all of them in turn.
	void Refill()
	{
		_queue.Clear();
		_taken = 0;
		Unseen( _far );
		if ( _queue.Count == 0 && !_far.Shown )
		{
			_far.UploadAll();
			_far.Show();
			_near.Guess( _far );
			_near.UploadAll();
			_near.Show();
		}
		if ( _queue.Count == 0 ) Unseen( _near );
		_settled = _queue.Count == 0;
		if ( !_settled ) return;
		if ( !_filled )
		{
			_filled = true;
			Log.Info( $"Frostbite: {_far.Count} light probes over the level and {_near.Count} round the camera in {_started.Elapsed.TotalSeconds:0.0} s" );
		}
		for ( int i = 0; i < AtOnce; i += 4 )
		{
			for ( int n = 0; n < 3; n++ ) _queue.Add( (_near, _nearCursor++ % _near.Count) );
			_queue.Add( (_far, _farCursor++ % _far.Count) );
		}
		_nearCursor %= _near.Count;
		_farCursor %= _far.Count;
	}

	void Unseen( FrostbiteProbeGrid grid )
	{
		for ( int p = 0; p < grid.Count && _queue.Count < AtOnce; p++ ) if ( grid.Updates[p] == 0 ) _queue.Add( (grid, p) );
	}

	// A frame's share of the queue, which the main thread and its helpers take probes from.
	sealed class Batch
	{
		public double Budget;
		public int First, Next, Running, Closed;
		public readonly Stopwatch Clock = Stopwatch.StartNew();
	}

	// What a thread works a probe out in.
	sealed class Scratch
	{
		public readonly Vector3[] Radiance = new Vector3[FrostbiteProbeRays.Count];
		public readonly float[] Distance = new float[FrostbiteProbeRays.Count];
	}

	void Help( Batch batch )
	{
		Interlocked.Increment( ref batch.Running );
		try { if ( Interlocked.CompareExchange( ref batch.Closed, 0, 0 ) == 0 ) Run( batch, new Scratch() ); }
		finally { Interlocked.Decrement( ref batch.Running ); }
	}

	void Run( Batch batch, Scratch scratch )
	{
		while ( batch.Clock.Elapsed.TotalMilliseconds < batch.Budget )
		{
			int i = batch.First + Interlocked.Increment( ref batch.Next ) - 1;
			if ( i >= _queue.Count ) return;
			Look( _queue[i].Grid, _queue[i].Probe, scratch );
		}
	}

	// A probe looks round. The first time it steps out of what it stands in.
	void Look( FrostbiteProbeGrid grid, int probe, Scratch scratch )
	{
		var rays = FrostbiteProbeRays.Set( grid.Updates[probe] );
		var place = grid.GridPosition( probe );
		bool clear = Cast( place + grid.Offset( probe ), rays, scratch, out var way );
		if ( grid.Updates[probe] == 0 && !clear )
		{
			var step = grid.Spacing * 0.45f;
			var ways = new[] { way, new Vector3( 0, 0, step.z ), new Vector3( step.x, 0, 0 ), new Vector3( -step.x, 0, 0 ), new Vector3( 0, step.y, 0 ), new Vector3( 0, -step.y, 0 ), new Vector3( 0, 0, -step.z ) };
			foreach ( var offset in ways )
			{
				if ( offset.IsNearZeroLength || MathF.Abs( offset.x ) > step.x || MathF.Abs( offset.y ) > step.y || MathF.Abs( offset.z ) > step.z ) continue;
				if ( !Cast( place + offset, rays, scratch, out _ ) ) continue;
				grid.Move( probe, offset );
				clear = true;
				break;
			}
			// With nowhere to go it stays, seeing nothing further than what it's in, so the probes round it light what's near.
			if ( !clear ) Cast( place, rays, scratch, out _ );
		}
		grid.Put( probe, rays, scratch.Radiance, scratch.Distance );
	}

	// Casts a probe's rays. False where the probe stands in something, with the shortest way out of it if it saw one.
	bool Cast( Vector3 at, FrostbiteProbeRays rays, Scratch scratch, out Vector3 way )
	{
		way = default;
		int inside = 0;
		float nearest = float.MaxValue;
		for ( int r = 0; r < FrostbiteProbeRays.Count; r++ )
		{
			var direction = rays.Directions[r];
			var tr = Scene.Trace.Ray( at, at + direction * Reach ).IgnoreDynamic().Run();
			if ( tr.StartedSolid )
			{
				Array.Clear( scratch.Radiance );
				Array.Clear( scratch.Distance );
				return false;
			}
			if ( !tr.Hit )
			{
				scratch.Distance[r] = Reach;
				scratch.Radiance[r] = SkyToward( direction );
			}
			else if ( Vector3.Dot( tr.Normal, direction ) > 0 )
			{
				// The inside of something: dark, and taken nearer than it is, so the probe lights nothing past it.
				inside++;
				scratch.Distance[r] = tr.Distance * 0.2f;
				scratch.Radiance[r] = default;
				if ( tr.Distance < nearest ) { nearest = tr.Distance; way = direction * (tr.Distance + 12); }
			}
			else
			{
				scratch.Distance[r] = tr.Distance;
				scratch.Radiance[r] = Shade( tr.HitPosition, tr.Normal, tr.GameObject );
			}
		}
		return inside <= InsideShare * FrostbiteProbeRays.Count;
	}

	// What a surface sends back: the sun and the lamps where it's lit by them, and the light the probes round it have.
	Vector3 Shade( Vector3 position, Vector3 normal, GameObject hit )
	{
		var light = _glow;
		float facing = Vector3.Dot( normal, _toSun );
		var from = position + normal * 2;
		if ( facing > 0 && !Scene.Trace.Ray( from, from + _toSun * Reach * 4 ).IgnoreDynamic().Run().Hit ) light += _sun * facing;
		if ( _lamps.Pick( position, normal, Random.Shared.NextSingle() ) is { } lamp && !Scene.Trace.Ray( from, lamp.From ).IgnoreDynamic().Run().Hit ) light += lamp.Light;
		var off = position + normal * 20;
		if ( _near.Covers( off ) && _near.Sample( off, normal ) is { } near ) light += near;
		else if ( _far.Covers( off ) ) light += _far.Sample( off, normal ) ?? Vector3.Zero;
		else light += SkyToward( normal );
		return light * AlbedoOf( hit );
	}

	Vector3 AlbedoOf( GameObject hit )
	{
		if ( hit is null ) return new Vector3( DefaultAlbedo );
		if ( _albedo.TryGetValue( hit, out var known ) ) return known;
		_asked[hit] = true;
		return new Vector3( DefaultAlbedo );
	}

	void ColorAsked()
	{
		foreach ( var go in _asked.Keys )
		{
			bool read = false;
			var texture = go.IsValid() ? go.Components.Get<ModelRenderer>( FindMode.EverythingInSelfAndParent )?.Model?.Materials.FirstOrDefault()?.GetTexture( "g_tColor" ) : null;
			var color = new Vector3( DefaultAlbedo );
			if ( texture is { IsValid: true } && !_textureColor.TryGetValue( texture, out color ) )
			{
				_textureColor[texture] = color = Average( texture );
				read = true;
			}
			_albedo[go] = color;
			_asked.TryRemove( go, out _ );
			// Reading a texture back waits on the GPU, so a frame reads one.
			if ( read ) return;
		}
	}

	static Vector3 Average( Texture texture )
	{
		var pixel = new float[4];
		try { texture.GetPixels<float>( (0, 0, 1, 1), 0, Math.Max( texture.Mips - 1, 0 ), pixel.AsSpan(), ImageFormat.RGBA32323232F, (1, 1) ); }
		catch ( Exception ) { return new Vector3( DefaultAlbedo ); }
		return new Vector3( Math.Clamp( pixel[0], LeastAlbedo, MostAlbedo ), Math.Clamp( pixel[1], LeastAlbedo, MostAlbedo ), Math.Clamp( pixel[2], LeastAlbedo, MostAlbedo ) );
	}
}
