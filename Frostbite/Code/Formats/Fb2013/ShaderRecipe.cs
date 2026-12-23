using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Dxbc;

namespace Frostbite.Fb2013;

/// <summary>
/// What a BF4 material's colour is made of, read by running its G-buffer pixel shader.
/// </summary>
public sealed class ShaderRecipe
{
	public Vector3 Scale;
	public List<Tap> Taps { get; } = new();
	// The share of a glow's tap the surface gives on average, with its other reads as they are (1: all of it), folded
	// into its tap.
	public float Lit = 1;

	public sealed class Tap
	{
		public string Texture;
		public int Register;
		// Where the read is from: 0 the mesh's UV, 1 its second UV, 2 the world position (Frostbite's axes, metres).
		public int Source;
		public bool World => Source == 2;
		// The read's coordinates: u = dot( U.xyz, source ) + U.w, v likewise.
		public Vector4 U, V;
		// The channel read in each UV quadrant (u >= 0 v >= 0, u &lt; 0, v &lt; 0, both): 0-3, or 4 for rgb.
		public int[] Channel = new int[4];
		public float[] Mean = new float[4];
		public Vector3 MeanRgb;
		// How far the albedo follows the read, per colour channel (1: in proportion).
		public Vector3 Weight;
		public bool Linear;
	}

	public static Action<string> Trace;

	const float Nudge = 0.05f;
	static readonly (float U, float V)[] Quadrants = { (0.37f, 0.41f), (-0.37f, 0.41f), (0.37f, -0.41f), (-0.37f, -0.41f) };

	// The recipe of a pass; null if its shader can't be run or its albedo doesn't come from its textures.
	public static ShaderRecipe Probe( SurfacePass pass, Func<string, SurfaceTexture> textures, Dictionary<string, Vector4> overrides, out string why )
	{
		why = null;
		var shader = Sm4Shader.Read( pass.Code, 0 );
		if ( shader is null || shader.Stage != 0 ) { why = "no shader"; return null; }
		var run = new Run( shader, pass, textures, overrides, false );
		if ( !run.Ok ) { why = "doesn't run"; return null; }
		return run.Probe( out why );
	}

	// The glow of an emission pass: its colour (linear, HDR) x at most one texture's factor, read with every texture
	// at full strength so the scale is the glow where the texture is white. Null when it adds nothing.
	public static ShaderRecipe ProbeEmission( SurfacePass pass, Func<string, SurfaceTexture> textures, Dictionary<string, Vector4> overrides, out string why )
	{
		why = null;
		var shader = Sm4Shader.Read( pass.Code, 0 );
		if ( shader is null || shader.Stage != 0 ) { why = "no shader"; return null; }
		SurfaceTexture Full( string name ) => textures( name ) is { } info ? new SurfaceTexture( new[] { 1f, 1f, 1f, 1f }, info.Deviation, info.Srgb ) : null;
		var run = new Run( shader, pass, Full, overrides, true, textures );
		if ( !run.Ok ) { why = "doesn't run"; return null; }
		return run.Probe( out why );
	}

	// What an emission pass adds where its textures are white, with these parameters over its graph's: the scale its
	// glow recipe takes for them. Null when the pass can't be run.
	public static Vector3? EmissionAt( SurfacePass pass, Dictionary<string, Vector4> overrides )
	{
		var shader = Sm4Shader.Read( pass.Code, 0 );
		if ( shader is null || shader.Stage != 0 ) return null;
		var white = new SurfaceTexture( new[] { 1f, 1f, 1f, 1f }, new float[4], false );
		var run = new Run( shader, pass, _ => white, overrides, true );
		return run.Ok ? run.Glow() : null;
	}

	sealed class Run
	{
		readonly Sm4Shader _shader;
		readonly Sm4Interpreter _cpu;
		readonly Dictionary<int, SurfaceTexture> _info = new();
		// An emission pass's textures as they are, where _info has them white.
		readonly Dictionary<int, SurfaceTexture> _real = new();
		readonly Dictionary<int, string> _names;
		readonly List<int> _inputs = new();
		readonly Dictionary<int, float[]> _defaults = new();
		int _world = -1, _uv = -1;
		// Reading an emission pass: its one target, linear, and at most one tap.
		readonly bool _emission;
		bool _worldGuessed;
		Vector3 _camera;
		(int Pc, int Channel, float Delta) _nudge = (-1, 0, 0);
		// A read kept white whatever its texture holds, with every read at its coordinates: the same texel's other
		// channels or another texture laid on it, which follow it.
		int _white = -1;
		(float U, float V) _whiteAt;
		readonly Dictionary<int, (int Register, float U, float V)> _reads = new();
		public bool Ok { get; }

		public Run( Sm4Shader shader, SurfacePass pass, Func<string, SurfaceTexture> textures, Dictionary<string, Vector4> overrides, bool emission, Func<string, SurfaceTexture> real = null )
		{
			_shader = shader;
			_emission = emission;
			_names = pass.Textures;
			_cpu = new Sm4Interpreter( shader );
			foreach ( var (register, name) in pass.Textures )
			{
				if ( textures( name ) is { } info ) _info[register] = info;
				if ( real?.Invoke( name ) is { } found ) _real[register] = found;
			}

			// The material's parameters and the camera; the engine's and the level's (external_) read 0.
			var sizes = new Dictionary<int, int>();
			foreach ( var v in shader.Variables ) if ( v.Slot >= 0 ) sizes[v.Slot] = Math.Max( sizes.GetValueOrDefault( v.Slot ), v.Offset + v.Size );
			foreach ( var (slot, size) in sizes ) _cpu.Constants[slot] = new float[(size + 15) / 16 * 4];
			foreach ( var v in shader.Variables )
			{
				if ( v.Slot < 0 ) continue;
				var cb = _cpu.Constants[v.Slot];
				float[] value = null;
				// external_ values are set per mesh, else the graph's default.
				var name = v.Name.StartsWith( "external_", StringComparison.Ordinal ) ? v.Name["external_".Length..] : v.Name;
				if ( overrides?.TryGetValue( name, out var o ) == true || pass.Vectors.TryGetValue( name, out o ) ) value = new[] { o.x, o.y, o.z, o.w };
				else if ( v.Default is { } d ) value = d;
				// Levolution progress: the level as it starts.
				if ( name.Contains( "Levolution", StringComparison.OrdinalIgnoreCase ) ) value = new float[4];
				if ( v.Name == "cameraPos" ) value = new[] { 0f, 0f, 0f };
				if ( value is null ) continue;
				for ( int k = 0; k < Math.Min( value.Length, v.Size / 4 ); k++ ) if ( v.Offset / 4 + k < cb.Length ) cb[v.Offset / 4 + k] = value[k];
			}

			foreach ( var input in shader.Inputs )
				if ( input.SystemValue == 0 && input.Register < _cpu.Inputs.Length ) { _inputs.Add( input.Register ); _defaults[input.Register] = new[] { 0.31f, 0.83f, 0.46f, 1f }; }
			_cpu.Sample = Sample;
			Ok = Execute() is not null;
		}

		(float, float, float, float) Sample( int pc, int register, float u, float v, float w )
		{
			_reads[pc] = (register, u, v);
			bool white = pc == _white || _white >= 0 && Math.Abs( u - _whiteAt.U ) < 1e-4f && Math.Abs( v - _whiteAt.V ) < 1e-4f;
			var m = white ? new[] { 1f, 1f, 1f, 1f } : _info.TryGetValue( register, out var info ) ? info.Mean : new[] { 0.5f, 0.5f, 0.5f, 1f };
			var t = new[] { m[0], m[1], m[2], m[3] };
			if ( _nudge.Pc == pc ) t[_nudge.Channel] += _nudge.Delta;
			return (t[0], t[1], t[2], t[3]);
		}

		float[][] Execute()
		{
			foreach ( var r in _inputs ) Array.Copy( _defaults[r], _cpu.Inputs[r], 4 );
			SetCamera( _camera );
			_reads.Clear();
			if ( !_cpu.Run() || _cpu.Discarded ) return null;
			return _cpu.Outputs.Select( o => o.ToArray() ).ToArray();
		}

		void SetCamera( Vector3 c )
		{
			foreach ( var v in _shader.Variables )
				if ( v.Name == "cameraPos" && v.Slot >= 0 ) { var cb = _cpu.Constants[v.Slot]; cb[v.Offset / 4] = c.x; cb[v.Offset / 4 + 1] = c.y; cb[v.Offset / 4 + 2] = c.z; }
		}

		public Vector3? Glow() => Execute() is { } o ? Albedo( o ) : null;

		// The share of the glow where its tap is white that the surface gives on average: the glow with its tap's read
		// white, its texture's other reads (elsewhere on it: a mask read at several scales) at their means and its gates
		// (which switch it off past a cutoff) across their spread as a normal one about their mean, over the glow with
		// them all white. Other textures stay white: one laid over the tap follows it. Folded into the tap:
		// factor' = share x factor.
		void Share( ShaderRecipe recipe, int tapPc, List<int> gates, float white, List<string> notes )
		{
			if ( recipe.Taps.Count == 0 || tapPc < 0 ) return;
			Execute();
			if ( !_reads.TryGetValue( tapPc, out var at ) ) return;
			_whiteAt = (at.U, at.V);
			var saved = _info.ToDictionary( x => x.Key, x => x.Value );
			if ( _real.TryGetValue( recipe.Taps[0].Register, out var own ) ) _info[recipe.Taps[0].Register] = own;
			float sum = 0, weights = 0;
			for ( int k = gates.Count > 0 ? -4 : 0; k <= (gates.Count > 0 ? 4 : 0); k++ )
			{
				float z = k * 0.5f, w = MathF.Exp( -z * z / 2 );
				foreach ( var g in gates )
				{
					var r = _real[g];
					_info[g] = new SurfaceTexture( r.Mean.Select( ( m, c ) => Math.Clamp( m + z * r.Deviation[c], 0f, 1f ) ).ToArray(), r.Deviation, r.Srgb );
				}
				_white = tapPc;
				var o = Execute();
				_white = -1;
				var a = o is null ? Vector3.Zero : Albedo( o );
				sum += w * Math.Max( a.x, Math.Max( a.y, a.z ) );
				weights += w;
			}
			foreach ( var (register, info) in saved ) _info[register] = info;
			float share = Math.Clamp( sum / weights / Math.Max( white, 1e-4f ), 0f, 1f );
			Trace?.Invoke( $"  share {share:F3}: glow {sum / weights:F3} as it is, {white:F3} white{(gates.Count > 0 ? ", gates t" + string.Join( " t", gates ) : "")}" );
			if ( share > 0.98f ) return;
			recipe.Lit = share;
			notes.Add( $"lit {share:F3}" );
			// factor = M + W (t - M) = M (1 - W) + W t; share x factor keeps that form with W' = share W, M' (1 - W') = share M (1 - W).
			static float Mean( float m, float w, float share ) => Math.Abs( 1 - share * w ) < 1e-3f ? m : share * m * (1 - w) / (1 - share * w);
			foreach ( var tap in recipe.Taps )
			{
				float w = (tap.Weight.x + tap.Weight.y + tap.Weight.z) / 3;
				for ( int q = 0; q < 4; q++ ) tap.Mean[q] = Mean( tap.Mean[q], w, share );
				tap.MeanRgb = new Vector3( Mean( tap.MeanRgb.x, tap.Weight.x, share ), Mean( tap.MeanRgb.y, tap.Weight.y, share ), Mean( tap.MeanRgb.z, tap.Weight.z, share ) );
				tap.Weight *= share;
			}
		}

		Vector3 Albedo( float[][] o ) => _emission ? new( Linear( o[0][0] ), Linear( o[0][1] ), Linear( o[0][2] ) ) : new( Sq( o[1][0] ), Sq( o[1][1] ), Sq( o[1][2] ) );
		static float Linear( float x ) => float.IsFinite( x ) ? Math.Max( 0, x ) : 0;
		static float Sq( float x ) => float.IsFinite( x ) ? Math.Max( 0, x ) * Math.Max( 0, x ) : 0;

		static float Distance( float[][] a, float[][] b )
		{
			float d = 0;
			for ( int i = 0; i < 4; i++ ) for ( int c = 0; c < 4; c++ ) { float x = a[i][c] - b[i][c]; if ( float.IsFinite( x ) ) d = Math.Max( d, Math.Abs( x ) ); }
			return d;
		}

		// The world position input: the one that, moved with the camera, leaves view-dependent terms unchanged.
		void FindWorld()
		{
			var start = new Vector3( 13.3f, 4.1f, 27.7f );
			foreach ( var r in _inputs ) _defaults[r] = new[] { start.x, start.y, start.z, 1f };
			var delta = new Vector3( 0.7f, 1.3f, -0.9f );
			float[][] baseline = null, moved = null;
			// A camera the surface faces, so its view terms don't saturate.
			foreach ( var offset in new[] { new Vector3( 3, 5, -4 ), new Vector3( -3, 5, 4 ), new Vector3( 3, -5, 4 ), new Vector3( -4, -3, -5 ), new Vector3( 5, 1, 2 ) } )
			{
				_camera = start + offset;
				baseline = Execute();
				_camera += delta;
				moved = Execute();
				_camera -= delta;
				if ( baseline is not null && moved is not null && Distance( baseline, moved ) > 1e-4f ) break;
			}
			Trace?.Invoke( $"base {(baseline is null ? "null" : string.Join( " | ", baseline.Take( 4 ).Select( o => string.Join( ",", o.Select( x => x.ToString( "F3" ) ) ) ) ))} moved {(moved is null || baseline is null ? -1 : Distance( baseline, moved ))}" );
			if ( baseline is null || moved is null || Distance( baseline, moved ) < 1e-4f )
			{
				// Nothing looks at the camera: BF4's passes put the world position first (TEXCOORD0). An emission pass
				// reads only what it needs, so its first input may well be the UV.
				_world = _emission ? -1 : _shader.Inputs.Where( i => i.SystemValue == 0 && (i.Mask & 7) == 7 ).Select( i => i.Register ).DefaultIfEmpty( -1 ).Min();
				_worldGuessed = true;
				Reset( start );
				return;
			}
			foreach ( var r in _inputs )
			{
				var keep = _defaults[r];
				_defaults[r] = new[] { keep[0] + delta.x, keep[1] + delta.y, keep[2] + delta.z, keep[3] };
				_camera += delta;
				var both = Execute();
				_camera -= delta;
				_defaults[r] = keep;
				Trace?.Invoke( $"v{r}: both {(both is null ? -1 : Distance( baseline, both ))}" );
				if ( both is not null && Distance( baseline, both ) < Distance( baseline, moved ) * 0.05f ) { _world = r; break; }
			}
			Reset( start );
		}

		void Reset( Vector3 world )
		{
			foreach ( var r in _inputs ) _defaults[r] = new[] { 0.31f, 0.83f, 0.46f, 1f };
			if ( _world >= 0 ) _defaults[_world] = new[] { world.x, world.y, world.z, 1f };
		}

		Dictionary<int, Dictionary<(int, int), (float, float)>> Jacobian()
		{
			var result = new Dictionary<int, Dictionary<(int, int), (float, float)>>();
			Execute();
			var baseline = _reads.ToDictionary( x => x.Key, x => x.Value );
			const float e = 0.01f;
			foreach ( var r in _inputs )
				for ( int c = 0; c < 4; c++ )
				{
					_defaults[r][c] += e;
					Execute();
					_defaults[r][c] -= e;
					foreach ( var (pc, read) in _reads )
					{
						if ( !baseline.TryGetValue( pc, out var b ) ) continue;
						float du = (read.U - b.U) / e, dv = (read.V - b.V) / e;
						if ( Math.Abs( du ) < 1e-4f && Math.Abs( dv ) < 1e-4f ) continue;
						if ( !result.TryGetValue( pc, out var m ) ) result[pc] = m = new();
						m[(r, c)] = (du, dv);
					}
				}
			return result;
		}

		public ShaderRecipe Probe( out string why )
		{
			why = null;
			FindWorld();
			var jacobian = Jacobian();
			// The UV: the input most of the material's own textures are read by.
			_uv = jacobian.Where( j => _reads.TryGetValue( j.Key, out var rd ) && _names.ContainsKey( rd.Register ) )
				.SelectMany( j => j.Value.Keys.Select( k => k.Item1 ) ).Where( r => r != _world )
				.GroupBy( r => r ).OrderByDescending( g => g.Count() ).Select( g => g.Key ).DefaultIfEmpty( -1 ).First();

			var perQuadrant = new List<Dictionary<int, (Vector3[] Pull, Vector3 Albedo)>>();
			var albedos = new Vector3[4];
			for ( int q = 0; q < 4; q++ )
			{
				if ( _uv >= 0 ) { _defaults[_uv][0] = Quadrants[q].U; _defaults[_uv][1] = Quadrants[q].V; }
				var outputs = Execute();
				if ( outputs is null ) { why = "discarded"; return null; }
				var albedo = Albedo( outputs );
				albedos[q] = albedo;
				var pulls = new Dictionary<int, (Vector3[], Vector3)>();
				foreach ( var pc in _reads.Keys.ToList() )
				{
					var pull = new Vector3[4];
					for ( int c = 0; c < 4; c++ )
					{
						_nudge = (pc, c, Nudge);
						var o = Execute();
						_nudge = (-1, 0, 0);
						if ( o is not null ) pull[c] = (Albedo( o ) - albedo) / Nudge;
					}
					pulls[pc] = (pull, albedo);
				}
				perQuadrant.Add( pulls );
			}

			var a0 = albedos[0];
			if ( a0.x + a0.y + a0.z < 1e-4f || !float.IsFinite( a0.x + a0.y + a0.z ) ) { why = $"no albedo ({a0})"; return null; }
			if ( _emission && Math.Max( a0.x, Math.Max( a0.y, a0.z ) ) < 0.05f ) { why = $"too faint to glow ({a0})"; return null; }
			if ( _uv >= 0 ) { _defaults[_uv][0] = Quadrants[0].U; _defaults[_uv][1] = Quadrants[0].V; }
			Execute();
			var reads0 = _reads.ToDictionary( x => x.Key, x => x.Value );

			// How much each read moves the albedo, weighed by how much its texture varies.
			float Importance( int pc, int c, int q )
			{
				if ( !perQuadrant[q].TryGetValue( pc, out var p ) || !reads0.TryGetValue( pc, out var rd ) ) return 0;
				float spread = _info.TryGetValue( rd.Register, out var info ) ? info.Deviation[c] : 0;
				var pull = p.Pull[c];
				return (Math.Abs( pull.x ) + Math.Abs( pull.y ) + Math.Abs( pull.z )) * spread;
			}
			var candidates = reads0.Keys.Where( pc => _names.ContainsKey( reads0[pc].Register ) && _info.ContainsKey( reads0[pc].Register ) )
				.Select( pc => (Pc: pc, Score: Enumerable.Range( 0, 4 ).Sum( q => Enumerable.Range( 0, 4 ).Sum( c => Importance( pc, c, q ) ) )) )
				.OrderByDescending( x => x.Score ).ToList();
			// A glow's shape brightens it. A texture whose white dims it (a flicker noise past its cutoff, probed with
			// every texture white) only modulates it: shaped by that, the whole surface would glow.
			var gates = new List<int>();
			if ( _emission )
			{
				float Lift( int pc ) => Enumerable.Range( 0, 4 ).Sum( q => perQuadrant[q].TryGetValue( pc, out var p ) ? p.Pull.Sum( v => v.x + v.y + v.z ) : 0 );
				gates = candidates.Where( x => Lift( x.Pc ) < 0 ).Select( x => reads0[x.Pc].Register ).Where( _real.ContainsKey ).Distinct().ToList();
				candidates = candidates.Where( x => Lift( x.Pc ) > 0 ).ToList();
			}
			if ( candidates.Count == 0 || candidates[0].Score < 1e-3f )
			{
				if ( _emission && _reads.Count == 0 ) { why = $"uniform glow {a0:F3}"; return new ShaderRecipe { Scale = a0 }; }
				why = "albedo doesn't follow its textures";
				return null;
			}

			foreach ( var cnd in candidates ) Trace?.Invoke( $"  pc {cnd.Pc} t{reads0[cnd.Pc].Register} {_names[reads0[cnd.Pc].Register]} score {cnd.Score:F4} pull {string.Join( " ", perQuadrant[0].GetValueOrDefault( cnd.Pc ).Pull ?? Array.Empty<Vector3>() )} dev {string.Join( ",", _info.GetValueOrDefault( reads0[cnd.Pc].Register )?.Deviation ?? Array.Empty<float>() )}" );
			var recipe = new ShaderRecipe();
			var notes = new List<string>();
			float firstScore = 0;
			int firstPc = -1;
			// Once a read is taken for one channel, its other channels compete too.
			var pool = candidates.Take( 4 ).Select( x => (x.Pc, Forced: -1, x.Score) ).ToList();
			while ( pool.Count > 0 && recipe.Taps.Count < (_emission ? 1 : 2) )
			{
				var (pc, forced, score) = pool[0];
				pool.RemoveAt( 0 );
				if ( recipe.Taps.Count > 0 && score < firstScore * 0.2f ) break;
				var rd = reads0[pc];
				var info = _info[rd.Register];
				var tap = new Tap { Texture = _names[rd.Register], Register = rd.Register, Linear = !info.Srgb };
				if ( !Coordinates( tap, jacobian.GetValueOrDefault( pc ), rd ) ) { notes.Add( $"t{rd.Register} read from an unknown input (world v{_world} uv v{_uv}: " + string.Join( " ", jacobian.GetValueOrDefault( pc )?.Select( k => $"v{k.Key.Item1}.{"xyzw"[k.Key.Item2]}" ) ?? Array.Empty<string>() ) + ")" ); continue; }

				// rgb when each colour channel follows its own, else the channel that pulls hardest.
				var pull0 = perQuadrant[0][pc].Pull;
				float diagonal = Math.Abs( pull0[0].x ) + Math.Abs( pull0[1].y ) + Math.Abs( pull0[2].z );
				float all = 0;
				for ( int c = 0; c < 3; c++ ) all += Math.Abs( pull0[c].x ) + Math.Abs( pull0[c].y ) + Math.Abs( pull0[c].z );
				int strong = Enumerable.Range( 0, 3 ).Count( c => Importance( pc, c, 0 ) > 0.2f * score / 4 );
				bool rgb = forced < 0 && strong >= 2 && diagonal > 0.7f * all;
				// A glow multiplies its colour by the texel: each channel lights its own, however little the others vary.
				if ( _emission && forced < 0 && diagonal > 0.7f * all )
					rgb = (Math.Abs( pull0[0].x ) > 1e-3f ? 1 : 0) + (Math.Abs( pull0[1].y ) > 1e-3f ? 1 : 0) + (Math.Abs( pull0[2].z ) > 1e-3f ? 1 : 0) >= 2;
				for ( int q = 0; q < 4; q++ )
				{
					int channel = rgb ? 4 : forced >= 0 ? forced : Enumerable.Range( 0, 4 ).OrderByDescending( c => Importance( pc, c, q ) ).First();
					tap.Channel[q] = channel;
					tap.Mean[q] = channel < 4 ? info.Mean[channel] : 0;
				}
				tap.MeanRgb = new Vector3( info.Mean[0], info.Mean[1], info.Mean[2] );
				if ( rgb ) tap.Weight = new Vector3( Elastic( pull0[0].x, info.Mean[0], a0.x ), Elastic( pull0[1].y, info.Mean[1], a0.y ), Elastic( pull0[2].z, info.Mean[2], a0.z ) );
				else
				{
					int c0 = tap.Channel[0];
					tap.Weight = new Vector3( Elastic( pull0[c0].x, info.Mean[c0], a0.x ), Elastic( pull0[c0].y, info.Mean[c0], a0.y ), Elastic( pull0[c0].z, info.Mean[c0], a0.z ) );
				}
				// One the albedo barely follows is as good as its mean.
				if ( Math.Max( Math.Abs( tap.Weight.x ), Math.Max( Math.Abs( tap.Weight.y ), Math.Abs( tap.Weight.z ) ) ) < 0.25f ) { notes.Add( $"t{rd.Register} weak" ); continue; }
				if ( recipe.Taps.Count == 0 ) { firstScore = score; firstPc = pc; }
				recipe.Taps.Add( tap );
				if ( !rgb && tap.Channel.All( c => c == tap.Channel[0] ) )
				{
					foreach ( var c in Enumerable.Range( 0, 4 ).Where( c => c != tap.Channel[0] ) )
						pool.Add( (pc, c, Enumerable.Range( 0, 4 ).Sum( q => Importance( pc, c, q ) )) );
					pool.Sort( ( x, y ) => y.Score.CompareTo( x.Score ) );
				}
			}
			if ( recipe.Taps.Count == 0 ) { why = string.Join( "; ", notes ); return null; }

			// albedo = scale x each tap's factor, which is its mean at the means: so scale = albedo / the means.
			var means = Vector3.One;
			foreach ( var tap in recipe.Taps ) means *= tap.Channel[0] == 4 ? Vector3.Max( tap.MeanRgb, new Vector3( 0.02f ) ) : new Vector3( Math.Max( tap.Mean[0], 0.02f ) );
			recipe.Scale = a0 / means;
			if ( _emission ) Share( recipe, firstPc, gates, Math.Max( a0.x, Math.Max( a0.y, a0.z ) ), notes );
			why = $"world v{_world}{(_worldGuessed ? "?" : "")} uv v{_uv} albedo {a0:F3}" + (notes.Count > 0 ? " (" + string.Join( "; ", notes ) + ")" : "");
			return recipe;
		}

		// albedo = scale x (mean + w (x - mean)), so d albedo / dx = albedo / mean x w.
		static float Elastic( float pull, float mean, float albedo ) => albedo < 1e-5f ? 0 : Math.Clamp( pull * Math.Max( mean, 0.02f ) / albedo, -4, 4 );

		bool Coordinates( Tap tap, Dictionary<(int, int), (float, float)> j, (int Register, float U, float V) read )
		{
			if ( j is null || j.Count == 0 )
			{
				tap.U = new Vector4( 0, 0, 0, read.U );
				tap.V = new Vector4( 0, 0, 0, read.V );
				return true;
			}
			var registers = j.Keys.Select( k => k.Item1 ).Distinct().ToList();
			if ( registers.Count != 1 ) return false;
			int reg = registers[0];
			if ( reg == _world )
			{
				tap.Source = 2;
				var src = _defaults[_world];
				var du = new Vector3( j.GetValueOrDefault( (reg, 0) ).Item1, j.GetValueOrDefault( (reg, 1) ).Item1, j.GetValueOrDefault( (reg, 2) ).Item1 );
				var dv = new Vector3( j.GetValueOrDefault( (reg, 0) ).Item2, j.GetValueOrDefault( (reg, 1) ).Item2, j.GetValueOrDefault( (reg, 2) ).Item2 );
				var p = new Vector3( src[0], src[1], src[2] );
				tap.U = new Vector4( du, read.U - Vector3.Dot( du, p ) );
				tap.V = new Vector4( dv, read.V - Vector3.Dot( dv, p ) );
				return true;
			}
			// The UV in .xy, the second UV set in .zw.
			bool first = j.Keys.All( k => k.Item2 <= 1 ), second = j.Keys.All( k => k.Item2 >= 2 );
			if ( reg != _uv || !first && !second ) return false;
			{
				int c = first ? 0 : 2;
				tap.Source = first ? 0 : 1;
				var src = _defaults[_uv];
				var du = new Vector2( j.GetValueOrDefault( (reg, c) ).Item1, j.GetValueOrDefault( (reg, c + 1) ).Item1 );
				var dv = new Vector2( j.GetValueOrDefault( (reg, c) ).Item2, j.GetValueOrDefault( (reg, c + 1) ).Item2 );
				var p = new Vector2( src[c], src[c + 1] );
				tap.U = new Vector4( du.x, du.y, 0, read.U - Vector2.Dot( du, p ) );
				tap.V = new Vector4( dv.x, dv.y, 0, read.V - Vector2.Dot( dv, p ) );
				return true;
			}
		}
	}

	public override string ToString() =>
		$"scale {Scale:F3}" + string.Concat( Taps.Select( t => $"\n   x {t.Texture} {(t.World ? "world" : "uv")} u {t.U:F3} v {t.V:F3} ch [{string.Join( ",", t.Channel )}] mean [{string.Join( ",", t.Mean.Select( m => m.ToString( "F3" ) ) )}] rgb {t.MeanRgb:F3} weight {t.Weight:F3}{(t.Linear ? " linear" : "")}" ) );
}
