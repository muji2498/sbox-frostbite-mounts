using System;
using System.Collections.Generic;
using System.Linq;

namespace Frostbite.Dxbc;

/// <summary>
/// A material's own pixel shader translated into a program the surface runs: its albedo, normal, smoothness and
/// the rest as the game's shader computes them, from the same textures.
/// </summary>
public sealed class GBufferProgram : IPixelProgram
{
	public ScalarProgram Program;
	// The textures by slot, and whether each is read with sRGB decoding.
	public string[] Textures { get; private set; }
	public bool[] Srgb;
	// And which are texture arrays.
	public bool[] Arrays;
	// The outputs' registers: albedo rgb (linear), normal xyz (Frostbite's world axes), smoothness, coverage; -1 where
	// the program doesn't give it.
	public int[] Albedo = { -1, -1, -1 }, Normal = { -1, -1, -1 };
	public int Smoothness = -1, Metalness = -1, Occlusion = -1, Opacity = -1, Through = -1, Kill = -1;
	// Light it gives off; -1 when none.
	public int[] Emission = { -1, -1, -1 };
	// The pass that adds its glow, where that's one of its own: what it gives off is a factor of the colour its
	// material's parameters make it.
	public GBufferProgram Glow;
	public string GlowNotes;
	// Drawn over what's behind it (a decal pass), its outputs premultiplied by coverage or not.
	public bool Blended;
	// Its shader never drops a pixel.
	public bool Solid;
	public bool ReadsColor;
	public string Notes;
	// What the program was laid out from, for checking it against the shader: its expressions, the output nodes in the
	// program's order, and each input component's register.
	public Sm4Expressions Expressions;
	public int[] Roots;
	public Dictionary<(int Register, int Component), int> Inputs;

	public static Action<string> Trace;

	// The world position probes from here, with the camera a little off it.
	static readonly Vector3 Start = new( 13.3f, 4.1f, 27.7f );

	/// <summary>
	/// Translates a pass; null, with why, when it can't. A texture the pass doesn't name is the material's own, found by
	/// the shader's name for it (texture_Diffuse is the material's Diffuse) through <paramref name="parameters"/>.
	/// </summary>
	public static GBufferProgram Translate( SurfacePass pass, Func<string, SurfaceTexture> textures, Dictionary<string, Vector4> overrides, Func<string, string> parameters, out string why )
	{
		var made = Translate( pass, textures, overrides, parameters, null, out why );
		if ( made is not null && pass.Glow is { } glow ) made.AddGlow( Translate( glow, textures, glow.ShowsMovie ? overrides : null, parameters, SameInputs( pass, glow ) ? made.Inputs : null, out made.GlowNotes ) );
		return made;
	}

	// Filled by the same vertex shader outputs.
	static bool SameInputs( SurfacePass a, SurfacePass b )
	{
		static IEnumerable<(string, int, int)> Of( SurfacePass pass ) => pass.Read().Inputs.Where( i => i.SystemValue == 0 ).Select( i => (i.Name, i.Index, i.Register) );
		return Of( a ).SequenceEqual( Of( b ) );
	}

	void AddGlow( GBufferProgram glow )
	{
		if ( glow is null || glow.Emission[0] < 0 || Emission[0] >= 0 ) return;
		var added = Enumerable.Range( 0, glow.Textures.Length ).Where( i => SlotOf( glow.Textures[i], glow.Srgb[i] ) < 0 ).ToList();
		if ( Textures.Length + added.Count > ScalarProgram.MaxSlots || Arrays.Count( x => x ) + added.Count( i => glow.Arrays[i] ) > ScalarProgram.MaxArrays ) return;
		Textures = Textures.Concat( added.Select( i => glow.Textures[i] ) ).ToArray();
		Srgb = Srgb.Concat( added.Select( i => glow.Srgb[i] ) ).ToArray();
		Arrays = Arrays.Concat( added.Select( i => glow.Arrays[i] ) ).ToArray();
		Glow = glow;
	}

	int SlotOf( string texture, bool srgb )
	{
		for ( int i = 0; i < Textures.Length; i++ ) if ( Textures[i] == texture && Srgb[i] == srgb ) return i;
		return -1;
	}

	// What its inputs are is taken from known where that says, as another pass of the surface's found them.
	static GBufferProgram Translate( SurfacePass pass, Func<string, SurfaceTexture> textures, Dictionary<string, Vector4> overrides, Func<string, string> parameters, Dictionary<(int, int), int> known, out string why )
	{
		why = null;
		var shader = pass.Read();
		if ( shader is null || shader.Stage != 0 ) { why = "no shader"; return null; }

		var named = new Dictionary<int, string>( pass.Textures );
		if ( parameters is not null )
			foreach ( var (register, _, name) in shader.Textures )
				if ( !named.ContainsKey( register ) && name.StartsWith( "texture_", StringComparison.Ordinal ) && parameters( name["texture_".Length..] ) is { } path )
					named[register] = path;

		var e = Sm4Expressions.Read( shader, name => Constant( shader, pass, overrides, name ), pass.Alone ? named.ContainsKey : null, pass.Inputs );
		if ( e.Failure is not null ) { why = e.Failure; return null; }

		var targets = pass.Targets( e, out why );
		if ( targets is null ) return null;
		var result = new GBufferProgram { Blended = targets.Blended, Solid = e.Kill == e.Zero };
		int[] albedo = targets.Albedo, normal = targets.Normal;
		int smoothness = targets.Smoothness, coverage = targets.Coverage;

		var means = new Dictionary<int, float[]>();
		foreach ( var (register, name) in named )
			means[register] = textures( name )?.Mean ?? new[] { 0.5f, 0.5f, 0.5f, 1f };
		float Mean( int register, float u, float v, float layer, int channel ) => means.TryGetValue( register, out var m ) ? m[channel] : 0.5f;

		var classes = Classify( e, targets, Mean, pass.Inputs?.Known ?? known, pass.Told, out var notes );

		int? Fixed( int register, int component ) => classes.TryGetValue( (register, component), out var r ) ? r : null;
		float Fallback( int register, int component ) => register == Sm4Expressions.TimeRegister ? 0 : 1;

		// Every output the program can give; normal and smoothness are dropped if they read what the surface can't give.
		var roots = new List<int>( albedo );
		// One that takes the ground's normal for its own has no tangent frame.
		bool given = pass.ReadsGround && normal[0] >= 0 && e.Reach( normal ).All( x => e.Nodes[x].Op != ScalarOp.Input );
		bool withNormal = normal[0] >= 0 && Clean( e, normal ) && (given || classes.ContainsKey( (-10, 0) ));
		if ( withNormal ) roots.AddRange( normal );
		bool withSmoothness = smoothness >= 0 && Clean( e, new[] { smoothness } );
		if ( withSmoothness ) roots.Add( smoothness );
		// Occlusion that comes to nothing is the level's, baked for it, not the surface's.
		bool withMetalness = Given( targets.Metalness ), withOcclusion = targets.Occlusion != e.Zero && Given( targets.Occlusion );
		if ( withMetalness ) roots.Add( targets.Metalness );
		if ( withOcclusion ) roots.Add( targets.Occlusion );
		// What lights the surface reads textures the material doesn't name: without them its glow is what's left.
		var emission = targets.Emission?.Select( x => e.Without( x, r => !named.ContainsKey( r ) ) ).ToArray();
		bool glows = emission is not null && Clean( e, emission ) && emission.Any( x => !e.IsConst( x ) || e.Nodes[x].Value > 0 );
		if ( glows ) roots.AddRange( emission );
		if ( coverage >= 0 ) roots.Add( coverage );
		if ( targets.Through >= 0 ) roots.Add( targets.Through );
		bool kills = !e.IsConst( e.Kill ) && Clean( e, new[] { e.Kill } );
		if ( kills ) roots.Add( e.Kill );

		bool Given( int root ) => root >= 0 && Clean( e, new[] { root } ) && !e.Reach( new[] { root } ).Any( x => e.Nodes[x].Reads && !named.ContainsKey( e.Nodes[x].Register ) );

		if ( e.Reach( roots ).Select( x => e.Nodes[x] ).FirstOrDefault( n => n is { Op: ScalarOp.Input, Register: <= Sm4Expressions.SunRegister } ) is { Op: ScalarOp.Input } engine ) { why = $"reads its level's light ({engine.Register}.{engine.Channel})"; return null; }
		var program = ScalarProgram.Build( e, roots, ( r, c ) => r == Sm4Expressions.CameraRegister ? ScalarProgram.Camera + c : r == Sm4Expressions.TimeRegister ? ScalarProgram.Time : Fixed( r, c ), Fallback, out why );
		if ( program is null ) return null;
		result.Program = program;
		result.Expressions = e;
		result.Roots = roots.ToArray();
		result.Inputs = classes.Where( x => x.Key.Item1 >= 0 ).ToDictionary( x => x.Key, x => x.Value );
		int k = 0;
		for ( int i = 0; i < 3; i++ ) result.Albedo[i] = program.Outputs[k++];
		if ( withNormal ) for ( int i = 0; i < 3; i++ ) result.Normal[i] = program.Outputs[k++];
		if ( withSmoothness ) result.Smoothness = program.Outputs[k++];
		if ( withMetalness ) result.Metalness = program.Outputs[k++];
		if ( withOcclusion ) result.Occlusion = program.Outputs[k++];
		if ( glows ) for ( int i = 0; i < 3; i++ ) result.Emission[i] = program.Outputs[k++];
		if ( coverage >= 0 ) result.Opacity = program.Outputs[k++];
		if ( targets.Through >= 0 ) result.Through = program.Outputs[k++];
		if ( kills ) result.Kill = program.Outputs[k++];
		result.Textures = program.Slots.Select( r => named.GetValueOrDefault( r ) ).ToArray();
		if ( result.Textures.Any( t => t is null ) )
		{
			var missing = program.Slots.Where( r => !named.ContainsKey( r ) ).Select( r => shader.Textures.FirstOrDefault( x => x.Register == r ).Name ?? $"t{r}" );
			why = $"reads a texture its material doesn't name; {string.Join( " ", missing )}";
			return null;
		}
		result.Srgb = result.Textures.Select( t => textures( t )?.Srgb ?? false ).ToArray();
		result.Arrays = program.Slots.Select( program.Arrays.Contains ).ToArray();
		result.ReadsColor = classes.Values.Any( r => r >= ScalarProgram.Color && r < ScalarProgram.Color + 4 );
		result.Notes = notes;
		why = $"{program.Count} instructions, {program.Slots.Count} textures{(withNormal ? "" : ", no normal")}{(withSmoothness ? "" : ", no smoothness")}{(glows ? ", glows" : "")}{(kills ? ", cut out" : "")}{(result.Blended ? ", blended" : "")}; {notes}";
		return result;
	}

	// Where frostbite_program.hlsl's programs leave what they give: albedo rgb, normal xyz, smoothness, coverage,
	// whether the pixel is dropped, metalness, occlusion, emission rgb and how much shows through.
	public const int OutAlbedo = 0, OutNormal = 3, OutSmoothness = 6, OutOpacity = 7, OutKill = 8, OutMetalness = 9, OutOcclusion = 10, OutEmission = 11, OutThrough = 14, OutCount = 15;

	/// <summary>
	/// The program as an HLSL function for frostbite_program.hlsl: <c>void name( float i[24], inout float o[15] )</c>.
	/// With <paramref name="killOnly"/>, only whether the pixel is dropped (null when it never is).
	/// </summary>
	public string Function( string name, bool killOnly )
	{
		var outputs = new List<int>();
		outputs.AddRange( new[] { OutAlbedo, OutAlbedo + 1, OutAlbedo + 2 } );
		if ( Normal[0] >= 0 ) outputs.AddRange( new[] { OutNormal, OutNormal + 1, OutNormal + 2 } );
		if ( Smoothness >= 0 ) outputs.Add( OutSmoothness );
		if ( Metalness >= 0 ) outputs.Add( OutMetalness );
		if ( Occlusion >= 0 ) outputs.Add( OutOcclusion );
		if ( Emission[0] >= 0 ) outputs.AddRange( new[] { OutEmission, OutEmission + 1, OutEmission + 2 } );
		if ( Opacity >= 0 ) outputs.Add( OutOpacity );
		if ( Through >= 0 ) outputs.Add( OutThrough );
		if ( Kill >= 0 ) outputs.Add( OutKill );
		return Glow is null || killOnly ? Function( name, outputs, killOnly )
			: Joined( Function( name, outputs, false ), Glow.Function( name, new() { OutEmission, OutEmission + 1, OutEmission + 2 }, false, this ) );
	}

	// Two functions of the same parameters as one that runs both.
	static string Joined( string first, string second )
	{
		int body = first.IndexOf( "{\n", StringComparison.Ordinal );
		return $"{first[..body]}{{\n{first[body..].TrimEnd()}\n{second[second.IndexOf( "{\n", StringComparison.Ordinal )..].TrimEnd()}\n}}\n";
	}

	// With its textures in the slots another program, whose glow it is, keeps them in.
	string Function( string name, List<int> outputs, bool killOnly, GBufferProgram within = null )
	{
		IReadOnlyList<int> roots = within is null ? Roots : Roots[3..6], slots = outputs;
		if ( killOnly )
		{
			if ( Kill < 0 ) return null;
			roots = new[] { Roots[^1] };
			slots = new[] { OutKill };
		}
		string Input( int register, int component ) =>
			register == Sm4Expressions.CameraRegister ? $"i[{ScalarProgram.Camera + component}]"
			: register == Sm4Expressions.TimeRegister ? $"i[{ScalarProgram.Time}]"
			: Inputs.TryGetValue( (register, component), out var at ) ? $"i[{at}]" : "1.0";
		return HlslProgram.Function( Expressions, name, roots, slots, Input, Texture,
			register => Srgb[Program.Slots.IndexOf( register )], "g_sProgram", ScalarProgram.FirstFree, OutCount );
		string Texture( int register )
		{
			int own = Program.Slots.IndexOf( register );
			var (program, slot) = within is null ? (this, own) : (within, within.SlotOf( Textures[own], Srgb[own] ));
			return program.Arrays[slot] ? $"ProgramArray( {program.ArrayIndexName( slot )} )" : program.TextureName( slot );
		}
	}

	/// <summary>What a material keeps a slot's texture as: arrays are numbered among themselves.</summary>
	public string TextureName( int slot ) => Arrays[slot] ? $"g_tArray{ArrayOf( slot )}" : $"g_tSlot{slot}";

	/// <summary>What frostbite_program.hlsl finds an array by.</summary>
	public string ArrayIndexName( int slot ) => $"g_flArray{ArrayOf( slot )}";

	int ArrayOf( int slot ) => Arrays.Take( slot ).Count( x => x );

	static bool Clean( Sm4Expressions e, IEnumerable<int> roots ) => e.Reach( roots ).All( x => e.Nodes[x].Op != ScalarOp.Unknown );

	// A constant's value: the material's, else its graph's in the pass, else the shader's default. Levolution's
	// progress reads as the level starts (0); the engine's own values read 0.
	static float[] Constant( Sm4Shader shader, SurfacePass pass, Dictionary<string, Vector4> overrides, string variable )
	{
		var name = variable.StartsWith( "external_", StringComparison.Ordinal ) ? variable["external_".Length..] : variable;
		if ( name.Contains( "Levolution", StringComparison.OrdinalIgnoreCase ) ) return null;
		if ( overrides?.TryGetValue( name, out var o ) == true || pass.Vectors.TryGetValue( name, out o ) ) return new[] { o.x, o.y, o.z, o.w };
		return shader.Variables.FirstOrDefault( v => v.Name == variable ).Default;
	}

	/// <summary>Whether a pass drops every pixel whatever its textures hold, its constants as its graph gives them.</summary>
	public static bool DropsAll( SurfacePass pass )
	{
		if ( pass.Read() is not { Stage: 0 } shader ) return false;
		var e = Sm4Expressions.Read( shader, name => Constant( shader, pass, null, name ), pass.Alone ? pass.Textures.ContainsKey : null, pass.Inputs );
		return e.Failure is null && e.IsConst( e.Kill ) && e.Kill != e.Zero;
	}

	/// <summary>
	/// What each input component is, as the program's register: the world position is the one that, moved with the
	/// camera, leaves what the shader writes as it was; the UVs are what texture reads are made of; the tangent frame
	/// is what turns the normal maps' flat normal into the surface's; the vertex colour is what's left. What
	/// <paramref name="given"/> (null when there's no telling) knows, it has outright, and with <paramref name="whole"/>
	/// that's all there is to know. The key (-10, 0) marks a tangent frame found.
	/// </summary>
	static Dictionary<(int, int), int> Classify( Sm4Expressions e, GBufferTargets targets, Func<int, float, float, float, int, float> sample, IReadOnlyDictionary<(int, int), int> given, bool whole, out string notes )
	{
		var result = new Dictionary<(int, int), int>();
		// Every component of the colour and normal targets: the camera may reach only the specular term.
		var normal = targets.Normal[0] >= 0 ? targets.Normal : new[] { e.Zero, e.Zero, e.Zero };
		var roots = targets.Albedo.Concat( normal ).Concat( e.Outputs[0] ).Concat( e.Outputs[1] ).Append( Math.Max( targets.Metalness, 0 ) ).Distinct().ToArray();
		var reached = e.Reach( roots );
		var inputs = reached.Select( x => e.Nodes[x] ).Where( n => n.Op == ScalarOp.Input && n.Register >= 0 ).GroupBy( n => n.Register )
			.ToDictionary( g => g.Key, g => g.Select( n => n.Channel ).Distinct().OrderBy( c => c ).ToArray() );
		if ( given is not null )
		{
			foreach ( var (register, components) in inputs )
				foreach ( int component in components )
					if ( given.TryGetValue( (register, component), out int at ) ) result[(register, component)] = at;
			if ( whole || inputs.All( i => i.Value.All( c => result.ContainsKey( (i.Key, c) ) ) ) )
			{
				result[(-10, 0)] = 0;
				notes = "inputs as its vertex shader fills them";
				return result;
			}
			result.Clear();
		}
		var registers = inputs.Keys.OrderBy( r => r ).ToList();
		var values = new Dictionary<(int, int), float>();
		var camera = Start + new Vector3( 3, 5, -4 );

		float[] Run( Vector3 cam )
		{
			var v = e.Evaluate( ( r, c ) => r == Sm4Expressions.CameraRegister ? At( cam, c ) : r == Sm4Expressions.TimeRegister ? 0 : values.GetValueOrDefault( (r, c), 0.5f ), sample );
			return roots.Select( x => v[x] ).ToArray();
		}
		static float Distance( float[] a, float[] b )
		{
			float d = 0;
			for ( int i = 0; i < a.Length; i++ ) { float x = a[i] - b[i]; if ( float.IsFinite( x ) ) d = Math.Max( d, Math.Abs( x ) ); }
			return d;
		}
		void Reset()
		{
			values.Clear();
			foreach ( var r in registers ) for ( int c = 0; c < 4; c++ ) values[(r, c)] = new[] { 0.31f, 0.53f, 0.46f, 0.7f }[c];
		}

		// The world position.
		int world = -1;
		Reset();
		var xyz = registers.Where( r => new[] { 0, 1, 2 }.All( inputs[r].Contains ) ).ToList();
		foreach ( var r in xyz ) for ( int c = 0; c < 3; c++ ) values[(r, c)] = At( Start, c );
		var delta = new Vector3( 0.7f, 1.3f, -0.9f );
		// A camera the surface faces from a few sides, so view terms that clamp somewhere still move.
		foreach ( var offset in new[] { new Vector3( 3, 5, -4 ), new Vector3( -3, 5, 4 ), new Vector3( 3, -5, 4 ), new Vector3( -4, -3, -5 ), new Vector3( 5, 1, 2 ) } )
		{
			camera = Start + offset;
			var baseline = Run( camera );
			float moved = Distance( baseline, Run( camera + delta ) );
			if ( moved < 1e-4f ) continue;
			foreach ( var r in xyz )
			{
				for ( int c = 0; c < 3; c++ ) values[(r, c)] = At( Start, c ) + At( delta, c );
				float both = Distance( baseline, Run( camera + delta ) );
				for ( int c = 0; c < 3; c++ ) values[(r, c)] = At( Start, c );
				if ( both < moved * 0.05f ) { world = r; break; }
			}
			break;
		}

		// The UVs: what texture reads are made of (the world position aside). A cube map is read by a direction.
		var coordinates = e.Reach( reached.Where( x => e.Nodes[x].Reads && !e.Shader.Cubes.Contains( e.Nodes[x].Register ) ).SelectMany( x => new[] { e.Nodes[x].A, e.Nodes[x].B } ) );
		var uvInputs = coordinates.Select( x => e.Nodes[x] ).Where( n => n.Op == ScalarOp.Input && n.Register >= 0 && n.Register != world )
			.Select( n => (n.Register, n.Channel) ).Distinct().ToList();
		// With no camera to find it by, the first three-component input is the world position when its texture reads
		// project it (a world-mapped floor), else what texture reads take as UVs.
		if ( world < 0 )
		{
			int guess = xyz.FirstOrDefault( r => uvInputs.Count( u => u.Register == r ) >= 2 && inputs[r].Length == 3 && !uvInputs.Any( u => u.Register == r && u.Channel == 3 ), -1 );
			if ( guess >= 0 && uvInputs.Select( u => u.Register ).Distinct().Count() > 1 ) world = guess;
			uvInputs.RemoveAll( u => u.Register == world );
		}
		if ( world >= 0 ) for ( int c = 0; c < 3; c++ ) result[(world, c)] = ScalarProgram.World + c;
		var uvNames = uvInputs.Select( u => $"v{u.Register}.{"xyzw"[u.Channel]}" ).ToList();
		// A UV whose halves lie apart, packed into what other vectors leave: which two go together is how they're read.
		var pairs = reached.Select( x => e.Nodes[x] ).Where( n => n.Reads && !e.Shader.Cubes.Contains( n.Register ) ).Select( n => (U: Half( n.A ), V: Half( n.B )) )
			.Where( p => p.U.Register >= 0 && p.V.Register >= 0 ).GroupBy( p => p ).OrderByDescending( g => g.Count() ).Select( g => g.Key ).ToList();
		(int Register, int Channel) Half( int node )
		{
			var found = e.Reach( new[] { node } ).Select( x => e.Nodes[x] ).Where( n => n.Op == ScalarOp.Input && uvInputs.Contains( (n.Register, n.Channel) ) ).Select( n => (n.Register, n.Channel) ).Distinct().ToList();
			return found.Count == 1 ? found[0] : (-1, 0);
		}
		if ( pairs.Any( p => p.U.Register != p.V.Register ) )
		{
			// Read along x and z, it's a place in the world.
			if ( world < 0 ) world = pairs.Where( p => p.U.Register == p.V.Register && xyz.Contains( p.U.Register ) && p.U.Channel + p.V.Channel == 2 && p.U.Channel != p.V.Channel ).Select( p => p.U.Register ).FirstOrDefault( -1 );
			if ( world >= 0 ) for ( int c = 0; c < 3; c++ ) result[(world, c)] = ScalarProgram.World + c;
			int to = ScalarProgram.Uv0;
			foreach ( var (u, v) in pairs )
			{
				if ( to > ScalarProgram.Uv1 || result.ContainsKey( u ) || result.ContainsKey( v ) ) continue;
				result[u] = to;
				result[v] = to + 1;
				to += ScalarProgram.Uv1 - ScalarProgram.Uv0;
			}
			uvInputs.Clear();
		}
		// The first register's xy is the UV, its zw the second UV set; a later register's xy is the second set.
		bool second = false;
		foreach ( var reg in uvInputs.Select( u => u.Register ).Distinct().OrderBy( r => r ) )
		{
			var used = uvInputs.Where( u => u.Register == reg ).Select( u => u.Channel ).ToList();
			bool first = !result.ContainsValue( ScalarProgram.Uv0 );
			if ( used.Any( c => c < 2 ) && (first || !second) )
			{
				int to = first ? ScalarProgram.Uv0 : ScalarProgram.Uv1;
				result[(reg, 0)] = to;
				result[(reg, 1)] = to + 1;
				second |= !first;
			}
			if ( used.Any( c => c >= 2 ) && !second )
			{
				result[(reg, 2)] = ScalarProgram.Uv1;
				result[(reg, 3)] = ScalarProgram.Uv1 + 1;
				second = true;
			}
		}

		// The tangent frame: rows (each axis's tangent, binormal and normal components) or columns (tangent, binormal,
		// normal), whichever turns the normal maps' mean, near flat, into the surface's normal.
		var normalInputs = e.Reach( normal ).Select( x => e.Nodes[x] ).Where( n => n.Op == ScalarOp.Input && n.Register >= 0 ).Select( n => n.Register ).ToHashSet();
		var frame = registers.Where( r => r != world && !result.ContainsKey( (r, 0) ) && normalInputs.Contains( r ) && new[] { 0, 1, 2 }.All( inputs[r].Contains ) ).ToList();
		string frameNote = "no frame";
		// The normal may read other vectors too (a vertex colour that blends its maps): the first three in a row that fit.
		var vectors = frame;
		for ( int start = 0; start == 0 && vectors.Count > 0 || start + 3 <= vectors.Count && !result.ContainsKey( (-10, 0) ); start++ )
		{
			frame = vectors.Skip( start ).Take( 3 ).ToList();
			var hypotheses = new List<(string Name, int[] Bases)>();
			if ( frame.Count == 3 ) hypotheses.Add( ("rows", null) );
			foreach ( var perm in Permutations( new[] { ScalarProgram.Tangent, ScalarProgram.Binormal, ScalarProgram.Normal }, frame.Count ) )
				hypotheses.Add( ("columns", perm) );
			var rng = new Random( 7 );
			var frames = Enumerable.Range( 0, 3 ).Select( _ => RandomFrame( rng ) ).ToList();
			(string Name, int[] Bases) best = default;
			float bestError = float.MaxValue;
			foreach ( var h in hypotheses )
			{
				float error = 0;
				foreach ( var (t, b, n) in frames )
				{
					Reset();
					if ( world >= 0 ) for ( int c = 0; c < 3; c++ ) values[(world, c)] = At( Start, c );
					for ( int i = 0; i < frame.Count; i++ )
						for ( int c = 0; c < 3; c++ )
							values[(frame[i], c)] = h.Bases is null ? At( new[] { t, b, n }[c], i ) : At( h.Bases[i] == ScalarProgram.Tangent ? t : h.Bases[i] == ScalarProgram.Binormal ? b : n, c );
					var v = e.Evaluate( ( r, c ) => r == Sm4Expressions.CameraRegister ? At( camera, c ) : r == Sm4Expressions.TimeRegister ? 0 : values.GetValueOrDefault( (r, c), 0.5f ), sample );
					var got = new Vector3( v[normal[0]], v[normal[1]], v[normal[2]] );
					error += got.Length < 1e-4f || !float.IsFinite( got.Length ) ? 2 : 1 - Vector3.Dot( got.Normal, n );
				}
				if ( error < bestError ) { bestError = error; best = h; }
			}
			if ( bestError / frames.Count < 0.15f )
			{
				for ( int i = 0; i < frame.Count; i++ )
					for ( int c = 0; c < 3; c++ )
						result[(frame[i], c)] = best.Bases is null ? new[] { ScalarProgram.Tangent, ScalarProgram.Binormal, ScalarProgram.Normal }[c] + i : best.Bases[i] + c;
				result[(-10, 0)] = 0;
				frameNote = $"frame {best.Name} v{string.Join( " v", frame )}";
			}
			else frameNote = $"no frame fits ({bestError / frames.Count:F2})";
		}

		if ( given is not null )
			foreach ( var (register, components) in inputs )
				foreach ( int component in components )
					if ( given.TryGetValue( (register, component), out int at ) ) result[(register, component)] = at;

		// What's left is the vertex colour.
		int color = registers.FirstOrDefault( r => r != world && !result.ContainsKey( (r, inputs[r][0]) ), -1 );
		if ( color >= 0 ) foreach ( var c in inputs[color].Where( c => !result.ContainsKey( (color, c) ) ) ) result[(color, c)] = ScalarProgram.Color + c;
		notes = $"world {(world >= 0 ? "v" + world : "none")}, uv {string.Join( " ", uvNames )}, {frameNote}{(color >= 0 ? $", colour v{color}" : "")}";
		Trace?.Invoke( notes );
		return result;
	}

	static float At( Vector3 v, int c ) => c == 0 ? v.x : c == 1 ? v.y : v.z;

	static IEnumerable<int[]> Permutations( int[] items, int count )
	{
		if ( count == 0 ) { yield return Array.Empty<int>(); yield break; }
		foreach ( var first in items )
			foreach ( var rest in Permutations( items.Where( x => x != first ).ToArray(), count - 1 ) )
				yield return new[] { first }.Concat( rest ).ToArray();
	}

	static (Vector3 T, Vector3 B, Vector3 N) RandomFrame( Random rng )
	{
		Vector3 R() => new( (float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1 );
		var n = R().Normal;
		var a = R();
		var t = (a - n * Vector3.Dot( a, n )).Normal;
		var b = Vector3.Cross( n, t );
		return (t, b, n);
	}
}
