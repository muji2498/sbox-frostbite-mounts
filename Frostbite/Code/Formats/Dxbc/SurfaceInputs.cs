using System;
using System.Collections.Generic;
using System.Linq;

namespace Frostbite.Dxbc;

/// <summary>What a value kept with each vertex is. A position that's its place in the world as it stands is <see cref="World"/>.</summary>
public enum VertexUse { Position, World, Skin, Sign, Normal, Tangent, Binormal, Color, Uv0, Uv1, Other }

/// <summary>
/// What a pixel shader's inputs are, read from how the vertex shader that fills them makes each from its vertices.
/// </summary>
public sealed class SurfaceInputs
{
	readonly Dictionary<(int Register, int Component), int> _known = new();
	readonly HashSet<(int Register, int Component)> _turned = new();
	readonly Dictionary<(int Register, int Component), float> _still = new();
	readonly Sm4Expressions _vertex;

	/// <summary>The program's register (<see cref="ScalarProgram"/>) for each input component that's one of the surface's own.</summary>
	public IReadOnlyDictionary<(int Register, int Component), int> Known => _known;

	/// <summary>Whether an input is the negative of what <see cref="Known"/> says.</summary>
	public bool Turned( int register, int component ) => _turned.Contains( (register, component) );

	/// <summary>
	/// What an input is all over a surface, where that isn't its vertices' to say; what the engine gives its object
	/// alone, such as how damaged it is, is zero as a level starts. What lies between it and the eye is left out: it's
	/// seen straight on, through no haze.
	/// </summary>
	public float? Still( int register, int component )
	{
		if ( _still.TryGetValue( (register, component), out float still ) ) return still;
		int node = _vertex.Outputs[register][component];
		if ( _vertex.IsConst( node ) ) return _vertex.Nodes[node].Value;
		return _vertex.Reach( new[] { node } ).Any( x => _vertex.Nodes[x] is { Op: ScalarOp.Input, Register: >= 0 } ) ? null : 0;
	}

	/// <summary>Whether its vertices lie where their positions alone put them: one for meshes kept another way can take
	/// something else for a bone's weight.</summary>
	public bool Suits { get; private set; } = true;

	SurfaceInputs( Sm4Expressions vertex ) => _vertex = vertex;

	/// <summary>
	/// Reads a vertex shader whose inputs are what <paramref name="uses"/> says, by semantic index and component; null
	/// when it can't be followed.
	/// </summary>
	public static SurfaceInputs Read( byte[] code, IReadOnlyDictionary<(int Index, int Component), (VertexUse Use, int Component)> uses )
	{
		if ( code is null || uses is null || Sm4Shader.Read( code, 0 ) is not { } shader ) return null;
		var vertex = Sm4Expressions.ReadVertex( shader );
		if ( vertex.Failure is not null ) return null;
		var result = new SurfaceInputs( vertex );
		var indices = shader.Inputs.GroupBy( i => i.Register ).ToDictionary( g => g.Key, g => g.First().Index );
		result.Find( shader, ( register, component ) => uses.GetValueOrDefault( (indices.GetValueOrDefault( register, -1 ), component), (VertexUse.Other, component) ) );
		return result;
	}

	/// <summary>
	/// Reads a vertex shader only for the inputs that say how far its mesh has faded out of sight, by a constant of the engine's:
	/// they're zero, as where it hasn't at all. Null when it can't be followed.
	/// </summary>
	public static SurfaceInputs ReadFaded( byte[] code, string fade )
	{
		if ( code is null || Sm4Shader.Read( code, 0 ) is not { } shader ) return null;
		var vertex = Sm4Expressions.ReadVertex( shader );
		if ( vertex.Failure is not null ) return null;
		var result = new SurfaceInputs( vertex );
		foreach ( int register in shader.Outputs.Where( o => o.SystemValue == 0 ).Select( o => o.Register ).Distinct() )
			for ( int c = 0; c < 4; c++ )
				if ( vertex.ReadsConstant( vertex.Outputs[register][c], fade ) ) result._still[(register, c)] = 0;
		return result;
	}

	// Which of the world's axes a value is the place along; null for one that's made of more than that. The measure is the
	// engine's own where it scales it, and a shader that wants the world's back has a constant for that, 1 where it isn't given.
	int? WorldAxis( int node, Func<int, int, (VertexUse Use, int Component)> use )
	{
		var axes = _vertex.Reach( new[] { node } ).Select( x => _vertex.Nodes[x] ).Where( n => n is { Op: ScalarOp.Input, Register: >= 0 } ).Select( n => use( n.Register, n.Channel ).Component ).Distinct().ToList();
		return axes.Count == 1 && axes[0] < 3 && _vertex.Nodes[node].Op is ScalarOp.Add or ScalarOp.Mad ? axes[0] : null;
	}

	void Find( Sm4Shader shader, Func<int, int, (VertexUse Use, int Component)> use )
	{
		// Vertices kept as they stand in the world are passed on as they are.
		bool placed = shader.Inputs.Any( i => use( i.Register, 0 ).Use == VertexUse.World );
		HashSet<VertexUse> From( int node ) => _vertex.Reach( new[] { node } ).Select( x => _vertex.Nodes[x] ).Where( n => n is { Op: ScalarOp.Input, Register: >= 0 } )
			.Select( n => use( n.Register, n.Channel ).Use ).Where( u => u is not (VertexUse.Skin or VertexUse.Sign) ).ToHashSet();
		if ( shader.Outputs.FirstOrDefault( o => o.Name == "SV_Position" ) is { } clip ) Suits = _vertex.Outputs[clip.Register].All( x => From( x ).All( u => u == VertexUse.Position ) );
		var outputs = shader.Outputs.Where( o => o.SystemValue == 0 ).Select( o => o.Register ).Distinct().OrderBy( r => r ).ToList();
		var directions = new Dictionary<(int Register, int Component), VertexUse>();
		foreach ( int register in outputs )
			for ( int c = 0; c < 4; c++ )
			{
				int node = _vertex.Outputs[register][c];
				if ( _vertex.Nodes[node] is { Op: ScalarOp.Input, Register: >= 0 } given )
				{
					var (what, component) = use( given.Register, given.Channel );
					if ( what is VertexUse.Color ) _known[(register, c)] = ScalarProgram.Color + component;
					else if ( what is VertexUse.Uv0 or VertexUse.Uv1 && component < 2 ) _known[(register, c)] = (what == VertexUse.Uv0 ? ScalarProgram.Uv0 : ScalarProgram.Uv1) + component;
					else if ( what is VertexUse.World && component < 3 ) _known[(register, c)] = ScalarProgram.World + component;
					if ( !placed || what is not (VertexUse.Normal or VertexUse.Tangent) ) continue;
				}
				var from = From( node );
				if ( placed && from.SetEquals( new[] { VertexUse.World } ) )
				{
					if ( WorldAxis( node, use ) is { } along ) _known[(register, c)] = ScalarProgram.World + along;
					else if ( c == 3 ) _still[(register, c)] = 1;
					continue;
				}
				// The way to the eye, in the surface's own frame.
				if ( from.Contains( VertexUse.Position ) && from.Contains( VertexUse.Normal ) ) _still[(register, c)] = from.Contains( VertexUse.Tangent ) ? 0 : 1;
				if ( from.Contains( VertexUse.Position ) && from.Contains( VertexUse.Tangent ) ) _still[(register, c)] = 0;
				if ( from.SetEquals( new[] { VertexUse.Normal, VertexUse.Tangent } ) || from.SetEquals( new[] { VertexUse.Binormal } ) ) directions[(register, c)] = VertexUse.Binormal;
				else if ( from.Count == 1 && from.First() is VertexUse.Position or VertexUse.Normal or VertexUse.Tangent ) directions[(register, c)] = from.First();
			}

		// A vector by its own components, or three registers each with one axis of all three.
		var axes = new Dictionary<(VertexUse Use, int Axis), (int Register, int Component)>();
		var rows = new List<int>();
		foreach ( int register in outputs )
		{
			var of = Enumerable.Range( 0, 3 ).Select( c => directions.TryGetValue( (register, c), out var u ) ? u : VertexUse.Other ).ToArray();
			if ( of[0] != VertexUse.Other && of.All( u => u == of[0] ) ) for ( int c = 0; c < 3; c++ ) Place( of[0], c, (register, c) );
			else if ( of.Distinct().Count() > 1 && of.All( u => u is VertexUse.Normal or VertexUse.Tangent or VertexUse.Binormal or VertexUse.Other ) && of.Any( u => u != VertexUse.Other ) ) rows.Add( register );
		}
		if ( rows.Count == 3 )
			for ( int axis = 0; axis < 3; axis++ )
				for ( int c = 0; c < 3; c++ )
					if ( directions.TryGetValue( (rows[axis], c), out var u ) ) Place( u, axis, (rows[axis], c) );

		void Place( VertexUse what, int axis, (int Register, int Component) at )
		{
			axes.TryAdd( (what, axis), at );
			_known[at] = axis + what switch { VertexUse.Position => ScalarProgram.World, VertexUse.Normal => ScalarProgram.Normal, VertexUse.Tangent => ScalarProgram.Tangent, _ => ScalarProgram.Binormal };
		}

		var random = new Random( 11 );
		var engine = new Dictionary<(int, int), float>();
		var skin = new[] { 0.4f, 0.3f, 0.2f, 0.1f };
		float[] Values( Vector3 position, Vector3 normal, Vector3 tangent, Vector3 binormal )
		{
			return _vertex.Evaluate( ( register, component ) =>
			{
				if ( register < 0 )
				{
					if ( !engine.TryGetValue( (register, component), out float e ) ) engine[(register, component)] = e = (float)random.NextDouble() + 0.1f;
					return e;
				}
				var (u, c) = use( register, component );
				float Of( Vector3 vector ) => c switch { 0 => vector.x, 1 => vector.y, 2 => vector.z, _ => 1 };
				return u switch { VertexUse.Position => Of( position ), VertexUse.Normal => Of( normal ), VertexUse.Tangent => Of( tangent ), VertexUse.Binormal => Of( binormal ), VertexUse.Sign => 1, VertexUse.Skin => skin[c & 3], _ => 0.5f };
			}, ( _, _, _, _, _ ) => 0.5f );
		}
		float[] At( VertexUse what, Vector3 position, Vector3 normal, Vector3 tangent, Vector3 binormal )
		{
			var v = Values( position, normal, tangent, binormal );
			return Enumerable.Range( 0, 3 ).Select( a => v[_vertex.Outputs[axes[(what, a)].Register][axes[(what, a)].Component]] ).ToArray();
		}
		var unit = new[] { new Vector3( 1, 0, 0 ), new Vector3( 0, 1, 0 ), new Vector3( 0, 0, 1 ) };
		var place = new Vector3( 0.3f, 0.7f, 0.2f );

		// The world's place for a vertex moves as it does; haze on the way to it doesn't.
		var near = new Dictionary<(int Register, int Component), bool>();
		foreach ( var step in unit )
		{
			var v = Enumerable.Range( 0, 3 ).Select( n => Values( place + step * n * 4, unit[0], unit[1], unit[2] ) ).ToArray();
			foreach ( var (at, _) in directions.Where( d => d.Value == VertexUse.Position ) )
			{
				int node = _vertex.Outputs[at.Register][at.Component];
				float first = v[1][node] - v[0][node], second = v[2][node] - v[1][node];
				near[at] = near.GetValueOrDefault( at, true ) && first > 0 && MathF.Abs( first - second ) < first * 1e-2f;
			}
		}
		foreach ( var (at, linear) in near )
			if ( !linear )
			{
				_known.Remove( at );
				_still[at] = at.Component == 3 ? 1 : 0;
			}

		// Whichever way its object is turned, a tangent lying where the normal would comes out as the normal would: the
		// other way, it's given negated. Likewise the binormal.
		if ( !Whole( VertexUse.Normal ) ) return;
		var turned = unit.Select( n => At( VertexUse.Normal, place, n, unit[0], unit[1] ) ).ToArray();
		static float Along( float[] a, float[] b ) => Enumerable.Range( 0, 3 ).Sum( i => a[i] * b[i] ) / MathF.Sqrt( Math.Max( a.Sum( x => x * x ) * b.Sum( x => x * x ), 1e-20f ) );
		Check( VertexUse.Tangent, k => Along( At( VertexUse.Tangent, place, unit[(k + 1) % 3], unit[k], unit[k] ), turned[k] ) );
		Check( VertexUse.Binormal, k => Along( At( VertexUse.Binormal, place, unit[(k + 1) % 3], unit[(k + 2) % 3], unit[k] ), turned[k] ) );

		bool Whole( VertexUse what ) => Enumerable.Range( 0, 3 ).All( a => axes.ContainsKey( (what, a) ) );

		void Check( VertexUse what, Func<int, float> along )
		{
			if ( !Whole( what ) ) return;
			const float Same = 0.999f;
			var signs = Enumerable.Range( 0, 3 ).Select( along ).ToArray();
			var of = directions.Where( d => d.Value == what && _known.ContainsKey( d.Key ) ).Select( d => d.Key ).ToList();
			if ( signs.All( s => s < -Same ) ) _turned.UnionWith( of );
			// Something else made from it.
			else if ( !signs.All( s => s > Same ) ) foreach ( var at in of ) _known.Remove( at );
		}
	}
}
