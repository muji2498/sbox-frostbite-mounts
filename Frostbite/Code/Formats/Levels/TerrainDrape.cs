using System;
using System.Collections.Generic;
using System.Linq;

namespace Frostbite.Levels;

/// <summary>
/// Lays what's drawn over the ground on it: each triangle is cut along the edges of the ground's own, so that it lies on them
/// exactly.
/// </summary>
public sealed class TerrainDrape
{
	// Metres along the side of the squares patches are found by.
	const float Square = 64;

	// Vertices closer than this, in metres, are one, and pieces of less than this, in square metres, nothing.
	const float Same = 1e-3f, Least = 1e-6f;

	// What's no further than this off the ground, in metres, lies on it.
	const float OnGround = 0.25f;

	/// <summary>Water this deep, in metres, is as good as any deeper.</summary>
	public const float Deep = 1.5f;

	// The side, in metres, of the squares water is cut into where it's shallower.
	const float Shallow = 2;

	readonly Dictionary<(int X, int Z), List<TerrainPatch>> _patches = new();

	/// <summary>The ground is <paramref name="patches"/> as they're drawn: two triangles between every four samples.</summary>
	public TerrainDrape( IEnumerable<TerrainPatch> patches )
	{
		foreach ( var patch in patches )
			foreach ( var at in Squares( patch.X, patch.Z, patch.X + patch.Size, patch.Z + patch.Size ) )
			{
				if ( !_patches.TryGetValue( at, out var list ) ) _patches[at] = list = new();
				list.Add( patch );
			}
	}

	static IEnumerable<(int X, int Z)> Squares( float x0, float z0, float x1, float z1 )
	{
		for ( int z = (int)MathF.Floor( z0 / Square ); z * Square < z1; z++ )
			for ( int x = (int)MathF.Floor( x0 / Square ); x * Square < x1; x++ ) yield return (x, z);
	}

	// A half plane: what's inside has x * X + z * Z + Offset over 0.
	readonly record struct Side( float X, float Z, float Offset )
	{
		// What's as good as on the line is on it.
		public float Of( in TerrainDecalVertex v )
		{
			float off = v.Position.x * X + v.Position.z * Z + Offset;
			return MathF.Abs( off ) < Same ? 0 : off;
		}
	}

	/// <summary>A decal that has no height, over the ground; where there's none under it, it's left out.</summary>
	public TerrainDecal Lay( TerrainDecal flat ) => Lay( flat, false );

	/// <summary>A decal that follows the ground, on it; what's above it, on a bridge say, stays as it is.</summary>
	public TerrainDecal Settle( TerrainDecal near ) => Lay( near, true );

	/// <summary>
	/// A river's or lake's surface with how deep it is, in metres, at each vertex: none where the ground is over it, and no
	/// more than <see cref="Deep"/>. It's cut into squares fine enough to show that along its shores, and left whole elsewhere.
	/// </summary>
	public TerrainDecal Fill( TerrainDecal water, out float[] depths )
	{
		var vertices = new List<TerrainDecalVertex>();
		var under = new List<float>();
		var indices = new List<int>();
		var known = new Dictionary<TerrainDecalVertex, int>();
		int Vertex( in TerrainDecalVertex v )
		{
			if ( known.TryGetValue( v, out int at ) ) return at;
			vertices.Add( v );
			under.Add( Height( v.Position.x, v.Position.z ) is { } ground ? Math.Clamp( v.Position.y - ground, 0, Deep ) : Deep );
			return known[v] = vertices.Count - 1;
		}

		for ( int i = 0; i + 2 < water.Indices.Length; i += 3 )
		{
			var triangle = new Piece();
			for ( int k = 0; k < 3; k++ ) triangle.Add( water.Vertices[water.Indices[i + k]] );
			triangle.Bounds( out float x0, out float z0, out float x1, out float z1 );
			foreach ( var (x, z) in Squares( x0, z0, x1, z1 ) ) Within( triangle, x * Square, z * Square, Square );
		}
		depths = under.ToArray();
		return water with { Vertices = vertices.ToArray(), Indices = indices.ToArray() };

		void Within( Piece whole, float x, float z, float size )
		{
			var piece = new Piece();
			whole.Cut( new Side( 1, 0, -x ), piece );
			piece.Cut( new Side( -1, 0, x + size ) );
			piece.Cut( new Side( 0, 1, -z ) );
			piece.Cut( new Side( 0, -1, z + size ) );
			if ( piece.Count < 3 ) return;
			if ( size > Shallow && HasShore( piece, x, z, size ) )
			{
				float half = size / 2;
				for ( int q = 0; q < 4; q++ ) Within( piece, x + (q & 1) * half, z + (q >> 1) * half, half );
				return;
			}
			int first = Vertex( piece[0] ), last = Vertex( piece[1] );
			for ( int k = 2; k < piece.Count; k++ )
			{
				int at = Vertex( piece[k] );
				if ( first != last && last != at && at != first ) indices.AddRange( new[] { first, last, at } );
				last = at;
			}
		}

		// Whether the water over a square is neither deep nor under the ground all over it.
		bool HasShore( Piece piece, float x, float z, float size )
		{
			if ( !_patches.TryGetValue( ((int)MathF.Floor( x / Square ), (int)MathF.Floor( z / Square )), out var patches ) ) return false;
			float low = float.MaxValue, high = float.MinValue;
			for ( int k = 0; k < piece.Count; k++ ) (low, high) = (MathF.Min( low, piece[k].Position.y ), MathF.Max( high, piece[k].Position.y ));
			bool deep = false, shallow = false, dry = false;
			foreach ( var patch in patches )
			{
				if ( patch.X >= x + size || patch.Z >= z + size || patch.X + patch.Size <= x || patch.Z + patch.Size <= z ) continue;
				int most = patch.Samples - 1;
				float along = most / patch.Size;
				int i0 = Math.Clamp( (int)MathF.Floor( (x - patch.X) * along ), 0, most ), i1 = Math.Clamp( (int)MathF.Ceiling( (x + size - patch.X) * along ), 0, most );
				int j0 = Math.Clamp( (int)MathF.Floor( (z - patch.Z) * along ), 0, most ), j1 = Math.Clamp( (int)MathF.Ceiling( (z + size - patch.Z) * along ), 0, most );
				for ( int j = j0; j <= j1; j++ )
					for ( int i = i0; i <= i1; i++ )
					{
						float ground = patch.Heights[j * patch.Samples + i];
						if ( patch.Holes && ground <= 0 || low - ground >= Deep ) deep = true;
						else if ( high - ground <= 0 ) dry = true;
						else shallow = true;
						if ( shallow || deep && dry ) return true;
					}
			}
			return false;
		}
	}

	// The ground's height at a place, null where there's none.
	float? Height( float x, float z ) => Ground( x, z )?.Height;

	/// <summary>The ground's height at a place, and the way it faces; null where there's none.</summary>
	public (float Height, Vector3 Normal)? Ground( float x, float z )
	{
		if ( !_patches.TryGetValue( ((int)MathF.Floor( x / Square ), (int)MathF.Floor( z / Square )), out var patches ) ) return null;
		foreach ( var patch in patches )
		{
			if ( x < patch.X || z < patch.Z || x > patch.X + patch.Size || z > patch.Z + patch.Size ) continue;
			int cells = patch.Samples - 1;
			float u = (x - patch.X) / patch.Size * cells, v = (z - patch.Z) / patch.Size * cells;
			int i = Math.Min( (int)u, cells - 1 ), j = Math.Min( (int)v, cells - 1 );
			if ( new Cell( patch, i, j ) is not { Hole: false } cell ) continue;
			var rise = u - i >= v - j ? cell.Second : cell.Third;
			return (cell.Height( u - i, v - j ), new Vector3( -rise.X, patch.Size / cells, -rise.Z ).Normal);
		}
		return null;
	}

	// The square between four samples. Its two triangles meet along the line from its first corner to its last.
	readonly struct Cell
	{
		readonly float _a, _b, _c, _d;
		public readonly bool Hole;

		public Cell( TerrainPatch patch, int i, int j )
		{
			int at = j * patch.Samples + i;
			(_a, _b, _c, _d) = (patch.Heights[at], patch.Heights[at + 1], patch.Heights[at + patch.Samples], patch.Heights[at + patch.Samples + 1]);
			Hole = patch.Holes && (_a <= 0 || _b <= 0 || _c <= 0 || _d <= 0);
		}

		// How far the ground rises across it on the triangle by its second corner, and on the one by its third.
		public (float X, float Z) Second => (_b - _a, _d - _b);
		public (float X, float Z) Third => (_d - _c, _c - _a);
		public float First => _a;
		public float Height( float u, float v ) => u >= v ? _a + Second.X * u + Second.Z * v : _a + Third.X * u + Third.Z * v;
	}

	bool LiesOnGround( in TerrainDecalVertex v ) => Height( v.Position.x, v.Position.z ) is { } ground && MathF.Abs( v.Position.y - ground ) <= OnGround;

	TerrainDecal Lay( TerrainDecal decal, bool settle )
	{
		var vertices = new List<TerrainDecalVertex>();
		var indices = new List<int>();
		var known = new Dictionary<(int, int, int, int, int), int>();
		int Vertex( in TerrainDecalVertex v )
		{
			int Rounded( float at ) => (int)MathF.Round( at / Same );
			var key = (Rounded( v.Position.x ), Rounded( v.Position.y ), Rounded( v.Position.z ), Rounded( v.Uv.x ), Rounded( v.Uv.y ));
			if ( known.TryGetValue( key, out int at ) ) return at;
			vertices.Add( v );
			return known[key] = vertices.Count - 1;
		}

		var seen = new HashSet<TerrainPatch>( ReferenceEqualityComparer.Instance );
		for ( int i = 0; i + 2 < decal.Indices.Length; i += 3 )
		{
			var triangle = new Piece();
			for ( int k = 0; k < 3; k++ ) triangle.Add( decal.Vertices[decal.Indices[i + k]] );
			if ( settle && !(LiesOnGround( triangle[0] ) && LiesOnGround( triangle[1] ) && LiesOnGround( triangle[2] )) )
			{
				for ( int k = 0; k < 3; k++ ) indices.Add( Vertex( triangle[k] ) );
				continue;
			}
			// Wound as the ground is, facing up.
			if ( triangle.Area() > 0 ) triangle.Turn();
			triangle.Bounds( out float x0, out float z0, out float x1, out float z1 );
			seen.Clear();
			foreach ( var square in Squares( x0, z0, x1, z1 ) )
				if ( _patches.TryGetValue( square, out var patches ) )
					foreach ( var patch in patches )
						if ( patch.X < x1 && patch.Z < z1 && patch.X + patch.Size > x0 && patch.Z + patch.Size > z0 && seen.Add( patch ) ) LayOver( patch, triangle );
		}
		return decal with { Vertices = vertices.ToArray(), Indices = indices.ToArray() };

		void LayOver( TerrainPatch patch, Piece triangle )
		{
			int cells = patch.Samples - 1;
			float step = patch.Size / cells;
			triangle.Bounds( out _, out float z0, out _, out float z1 );
			var row = new Piece();
			var cell = new Piece();
			var half = new Piece();
			for ( int j = At( z0 - patch.Z ); j <= At( z1 - patch.Z ); j++ )
			{
				float z = patch.Z + j * step;
				triangle.Cut( new Side( 0, 1, -z ), row );
				row.Cut( new Side( 0, -1, z + step ) );
				if ( row.Count < 3 ) continue;
				row.Bounds( out float x0, out _, out float x1, out _ );
				for ( int i = At( x0 - patch.X ); i <= At( x1 - patch.X ); i++ )
				{
					float x = patch.X + i * step;
					var ground = new Cell( patch, i, j );
					if ( ground.Hole ) continue;
					row.Cut( new Side( 1, 0, -x ), cell );
					cell.Cut( new Side( -1, 0, x + step ) );
					if ( cell.Count < 3 ) continue;
					cell.Cut( new Side( 1, -1, z - x ), half );
					Add( half, x, z, ground.First, ground.Second.X / step, ground.Second.Z / step );
					cell.Cut( new Side( -1, 1, x - z ), half );
					Add( half, x, z, ground.First, ground.Third.X / step, ground.Third.Z / step );
				}
			}
			int At( float along ) => Math.Clamp( (int)MathF.Floor( along / step ), 0, cells - 1 );
		}

		// A piece on one triangle of the ground, by its height at a place and how it rises from there.
		void Add( Piece piece, float x, float z, float height, float alongX, float alongZ )
		{
			if ( piece.Count < 3 || -piece.Area() < Least ) return;
			int first = 0, last = 0;
			for ( int k = 0; k < piece.Count; k++ )
			{
				var v = piece[k];
				int at = Vertex( v with { Position = new Vector3( v.Position.x, height + (v.Position.x - x) * alongX + (v.Position.z - z) * alongZ, v.Position.z ) } );
				if ( k == 0 ) first = at;
				else if ( k > 1 && at != last && last != first && at != first )
				{
					indices.Add( first );
					indices.Add( last );
					indices.Add( at );
				}
				last = at;
			}
		}
	}

	// A convex polygon, cut down side by side.
	sealed class Piece
	{
		// A triangle cut by the sides of half a square, or by those of squares within one another, has no more corners than this.
		const int Most = 12;
		TerrainDecalVertex[] _corners = new TerrainDecalVertex[Most], _spare = new TerrainDecalVertex[Most];

		public int Count { get; private set; }
		public ref readonly TerrainDecalVertex this[int i] => ref _corners[i];

		public void Add( in TerrainDecalVertex v ) => _corners[Count++] = v;

		public void Turn() => Array.Reverse( _corners, 0, Count );

		// Twice this is the cross product of its sides: under 0 when it faces up.
		public float Area()
		{
			float sum = 0;
			var from = _corners[0].Position;
			for ( int i = 2; i < Count; i++ )
			{
				var (a, b) = (_corners[i - 1].Position - from, _corners[i].Position - from);
				sum += a.x * b.z - b.x * a.z;
			}
			return sum / 2;
		}

		public void Bounds( out float x0, out float z0, out float x1, out float z1 )
		{
			x0 = z0 = float.MaxValue;
			x1 = z1 = float.MinValue;
			for ( int i = 0; i < Count; i++ )
			{
				var p = _corners[i].Position;
				x0 = MathF.Min( x0, p.x );
				z0 = MathF.Min( z0, p.z );
				x1 = MathF.Max( x1, p.x );
				z1 = MathF.Max( z1, p.z );
			}
		}

		public void Cut( Side side )
		{
			Cut( side, _spare, out int count );
			(_corners, _spare) = (_spare, _corners);
			Count = count;
		}

		public void Cut( Side side, Piece into )
		{
			Cut( side, into._corners, out int count );
			into.Count = count;
		}

		void Cut( Side side, TerrainDecalVertex[] into, out int count )
		{
			count = 0;
			if ( Count == 0 ) return;
			ref readonly var last = ref _corners[Count - 1];
			float from = side.Of( last );
			for ( int i = 0; i < Count; i++ )
			{
				ref readonly var corner = ref _corners[i];
				float to = side.Of( corner );
				if ( from > 0 && to < 0 || from < 0 && to > 0 ) into[count++] = Between( last, corner, from / (from - to) );
				if ( to >= 0 ) into[count++] = corner;
				last = ref corner;
				from = to;
			}
		}

		static TerrainDecalVertex Between( in TerrainDecalVertex a, in TerrainDecalVertex b, float t ) => new( a.Position + (b.Position - a.Position) * t,
			a.Normal + (b.Normal - a.Normal) * t, a.Tangent + (b.Tangent - a.Tangent) * t, a.Uv + (b.Uv - a.Uv) * t, a.Mask + (b.Mask - a.Mask) * t );
	}
}
