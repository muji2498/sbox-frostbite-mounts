using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Levels;
using Frostbite.Resources;

namespace FrostbiteMounts;

/// <summary>
/// A level's terrain as a model.
/// </summary>
static class FrostbiteTerrain
{
	// Metres of terrain per model.
	const float CellSize = 1024;

	// The deepest a skirt hangs, in grid steps of its patch, and how far past the ground beside it, in metres.
	const float SkirtSteps = 2, SkirtMargin = 0.05f;

	// The finest spacing drawn and collided with, in metres. Finer patches are point sampled down, but for those with holes:
	// a doorway's hole is only a few samples wide.
	const float DrawSpacing = 1, CollisionSpacing = 2;

	/// <summary>The patches as they're drawn.</summary>
	public static List<TerrainPatch> Drawn( IEnumerable<TerrainPatch> patches ) => patches.Select( p => Coarsen( p, DrawSpacing ) ).ToList();

	static TerrainPatch Coarsen( TerrainPatch patch, float spacing )
	{
		if ( patch.Holes ) return patch;
		int n = patch.Samples, stride = 1;
		while ( patch.Size / (n - 1) * stride * 2 <= spacing && (n - 1) % (stride * 2) == 0 ) stride *= 2;
		if ( stride == 1 ) return patch;

		int m = (n - 1) / stride + 1;
		var heights = new float[m * m];
		for ( int j = 0; j < m; j++ )
			for ( int i = 0; i < m; i++ )
				heights[j * m + i] = patch.Heights[j * stride * n + i * stride];
		return patch with { Samples = m, Heights = heights };
	}

	static bool[] Holes( TerrainPatch patch )
	{
		var holes = new bool[patch.Heights.Length];
		if ( patch.Holes )
			for ( int k = 0; k < holes.Length; k++ ) holes[k] = patch.Heights[k] <= 0;
		return holes;
	}

	static bool InHole( bool[] holes, int a, int b, int c, int d ) => holes[a] || holes[b] || holes[c] || holes[d];

	/// <summary>
	/// One model's worth of terrain, ready to hand to the GPU and physics. Its collision has the material of each of its triangles, where the
	/// terrain's are read.
	/// </summary>
	public sealed record Cell( FrostbiteModelLoader.ModelVertex[] Vertices, int[] Indices, List<Vector3> CollisionPoints, List<int> CollisionIndices,
		List<byte> CollisionMaterials, BBox Bounds );

	/// <summary>The terrain's geometry, cell by cell. Touches nothing of the engine's, so it can run on any thread.</summary>
	public static List<Cell> Geometry( IReadOnlyList<TerrainPatch> patches, TerrainMaterials materials )
	{
		var drawn = Drawn( patches );
		return patches.GroupBy( CellAt ).Select( c => CellOf( c.ToList(), drawn, materials ) ).Where( c => c is not null ).ToList();
	}

	/// <summary>What the ground is made of; null in games whose materials' surfaces aren't known, and where it can't be read.</summary>
	public static TerrainMaterials Materials( AssetDatabase db, string terrain )
	{
		if ( db.Conventions.MaterialSurfaces is null ) return null;
		try { return TerrainMaterials.Read( db, terrain ); }
		catch ( Exception e )
		{
			db.Log?.Invoke( $"couldn't read {terrain}'s materials: {e.Message}" );
			return null;
		}
	}

	static (float, float) CellAt( TerrainPatch patch ) => (MathF.Floor( patch.X / CellSize ), MathF.Floor( patch.Z / CellSize ));

	// A patch's height along one of its edges, null in a hole. An edge runs along x or z, on the patch's low or high side.
	static float? EdgeHeight( TerrainPatch patch, bool alongX, bool high, float at )
	{
		int n = patch.Samples, side = high ? n - 1 : 0;
		float k = (at - (alongX ? patch.X : patch.Z)) / patch.Size * (n - 1);
		int i = Math.Clamp( (int)MathF.Floor( k ), 0, n - 2 );
		float a = patch.Heights[alongX ? side * n + i : i * n + side], b = patch.Heights[alongX ? side * n + i + 1 : (i + 1) * n + side];
		return patch.Holes && (a <= 0 || b <= 0) ? null : a + (b - a) * Math.Clamp( k - i, 0, 1 );
	}

	// How deep an edge's skirt hangs at each sample: to the ground beside it, which a patch of another spacing has
	// lower in places. Any deeper and it shows in the tunnels under the ground.
	static float[] SkirtDrops( TerrainPatch patch, IReadOnlyList<TerrainPatch> drawn, bool alongX, bool high )
	{
		const float Near = 0.01f;
		int n = patch.Samples;
		float step = patch.Size / (n - 1), most = step * SkirtSteps;
		float Start( TerrainPatch p ) => alongX ? p.X : p.Z;
		float Side( TerrainPatch p, bool far ) => (alongX ? p.Z : p.X) + (far ? p.Size : 0);
		float start = Start( patch ), line = Side( patch, high );
		var beside = drawn.Where( p => MathF.Abs( Side( p, !high ) - line ) < Near && Start( p ) < start + patch.Size - Near && Start( p ) + p.Size > start + Near ).ToList();

		var drops = new float[n];
		if ( beside.Count == 0 ) { Array.Fill( drops, most ); return drops; }
		int parts = Math.Max( 1, (int)MathF.Round( step / beside.Min( p => p.Size / (p.Samples - 1) ) ) );
		for ( int k = 0; k < n - 1; k++ )
		{
			float below = 0;
			for ( int j = 0; j <= parts; j++ )
			{
				float at = start + (k + (float)j / parts) * step;
				if ( beside.Find( p => at > Start( p ) - Near && at < Start( p ) + p.Size + Near ) is not { } other ) below = most;
				else if ( EdgeHeight( patch, alongX, high, at ) is { } own && EdgeHeight( other, alongX, !high, at ) is { } ground ) below = MathF.Max( below, own - ground );
			}
			float drop = MathF.Min( most, below + SkirtMargin );
			drops[k] = MathF.Max( drops[k], drop );
			drops[k + 1] = MathF.Max( drops[k + 1], drop );
		}
		return drops;
	}

	public static Model Build( string name, IReadOnlyList<Cell> cells, Material material, GameConventions conventions )
	{
		if ( cells.Count == 0 ) return null;
		var builder = Model.Builder.WithName( name );
		var surfaces = new FrostbiteSurfaces( builder, conventions );
		foreach ( var cell in cells )
		{
			var mesh = new Mesh( material ) { Bounds = cell.Bounds };
			mesh.CreateVertexBuffer( cell.Vertices.Length, cell.Vertices.AsSpan() );
			mesh.CreateIndexBuffer( cell.Indices.Length, cell.Indices.AsSpan() );
			builder.AddMesh( mesh );
			builder.AddTraceMesh( cell.Vertices, cell.Indices );
			if ( cell.CollisionMaterials is null ) builder.AddCollisionMesh( cell.CollisionPoints, cell.CollisionIndices );
			else builder.AddCollisionMesh( cell.CollisionPoints, cell.CollisionIndices, surfaces.Of( cell.CollisionMaterials ) );
		}
		return FrostbiteMaterials.Anchor( builder.Create(), material );
	}

	static Cell CellOf( List<TerrainPatch> patches, IReadOnlyList<TerrainPatch> drawn, TerrainMaterials materials )
	{
		var vertices = new List<FrostbiteModelLoader.ModelVertex>();
		var indices = new List<int>();
		var collisionPoints = new List<Vector3>();
		var collisionIndices = new List<int>();
		var collisionMaterials = materials is null ? null : new List<byte>();
		var mins = new Vector3( float.MaxValue );
		var maxs = new Vector3( float.MinValue );

		// The patches skirts can hang beside: those that reach this cell's.
		float lowX = patches.Min( p => p.X ) - 1, highX = patches.Max( p => p.X + p.Size ) + 1;
		float lowZ = patches.Min( p => p.Z ) - 1, highZ = patches.Max( p => p.Z + p.Size ) + 1;
		drawn = drawn.Where( p => p.X < highX && p.X + p.Size > lowX && p.Z < highZ && p.Z + p.Size > lowZ ).ToList();

		foreach ( var coarse in patches.Select( p => Coarsen( p, CollisionSpacing ) ) )
		{
			int n = coarse.Samples, collisionFirst = collisionPoints.Count;
			float step = coarse.Size / (n - 1);
			var collisionHoles = Holes( coarse );
			for ( int j = 0; j < n; j++ )
				for ( int i = 0; i < n; i++ )
					collisionPoints.Add( FrostbiteModelLoader.ConvertPosition( new Vector3( coarse.X + i * step, coarse.Heights[j * n + i], coarse.Z + j * step ) ) );
			for ( int j = 0; j < n - 1; j++ )
				for ( int i = 0; i < n - 1; i++ )
				{
					int a = j * n + i;
					if ( InHole( collisionHoles, a, a + 1, a + n, a + n + 1 ) ) continue;
					foreach ( var index in Quad( a, a + 1, a + n, a + n + 1 ) ) collisionIndices.Add( collisionFirst + index );
					if ( materials is null ) continue;
					byte ground = (byte)materials.At( coarse.X + (i + 0.5f) * step, coarse.Z + (j + 0.5f) * step );
					collisionMaterials.Add( ground );
					collisionMaterials.Add( ground );
				}
		}

		foreach ( var patch in patches.Select( p => Coarsen( p, DrawSpacing ) ) )
		{
			int n = patch.Samples;
			float step = patch.Size / (n - 1);
			int first = vertices.Count;
			var holes = Holes( patch );

			float Height( int i, int j ) => patch.Heights[Math.Clamp( j, 0, n - 1 ) * n + Math.Clamp( i, 0, n - 1 )];
			// For normals, a hole's neighbours lean as if it were level with them.
			float Slope( int i, int j, int ci, int cj ) => holes[Math.Clamp( j, 0, n - 1 ) * n + Math.Clamp( i, 0, n - 1 )] ? Height( ci, cj ) : Height( i, j );

			for ( int j = 0; j < n; j++ )
				for ( int i = 0; i < n; i++ )
				{
					var position = new Vector3( patch.X + i * step, Height( i, j ), patch.Z + j * step );
					float dx = (Slope( i + 1, j, i, j ) - Slope( i - 1, j, i, j )) / (step * (i == 0 || i == n - 1 ? 1 : 2));
					float dz = (Slope( i, j + 1, i, j ) - Slope( i, j - 1, i, j )) / (step * (j == 0 || j == n - 1 ? 1 : 2));
					var normal = new Vector3( -dx, 1, -dz ).Normal;
					vertices.Add( Vertex( position, normal ) );
				}

			for ( int k = first; k < vertices.Count; k++ )
			{
				var p = vertices[k].Position;
				mins = Vector3.Min( mins, p );
				maxs = Vector3.Max( maxs, p );
			}
			for ( int j = 0; j < n - 1; j++ )
				for ( int i = 0; i < n - 1; i++ )
				{
					int a = j * n + i, b = a + 1, c = a + n, d = c + 1;
					if ( InHole( holes, a, b, c, d ) ) continue;
					foreach ( var index in Quad( a, b, c, d ) ) indices.Add( first + index );
				}

			// Skirts: each edge again, lower, joined to the edge.
			void Skirt( Func<int, int> edgeIndex, bool alongX, bool high )
			{
				var drops = SkirtDrops( patch, drawn, alongX, high );
				// Wound like the surface, which faces up: an edge facing -z or +x needs flipping.
				bool flip = alongX != high;
				int skirtFirst = vertices.Count;
				for ( int k = 0; k < n; k++ )
				{
					var top = vertices[first + edgeIndex( k )];
					var down = top;
					down.Position -= Vector3.Up * drops[k] * FrostbiteModelLoader.Scale;
					vertices.Add( down );
				}
				for ( int k = 0; k < n - 1; k++ )
				{
					if ( holes[edgeIndex( k )] || holes[edgeIndex( k + 1 )] ) continue;
					int a = first + edgeIndex( k ), b = first + edgeIndex( k + 1 ), c = skirtFirst + k, d = skirtFirst + k + 1;
					var quad = Quad( a, b, c, d );
					if ( flip ) (quad[1], quad[2], quad[4], quad[5]) = (quad[2], quad[1], quad[5], quad[4]);
					indices.AddRange( quad );
				}
			}
			Skirt( k => k, true, false );
			Skirt( k => (n - 1) * n + k, true, true );
			Skirt( k => k * n, false, false );
			Skirt( k => k * n + n - 1, false, true );
		}

		if ( indices.Count == 0 ) return null;
		return new Cell( vertices.ToArray(), indices.ToArray(), collisionPoints, collisionIndices, collisionMaterials, new BBox( mins, maxs ) );
	}

	// Its triangles meet along the line from a to d, as those of the game's terrain do.
	static int[] Quad( int a, int b, int c, int d ) => new[] { a, c, d, a, d, b };

	static FrostbiteModelLoader.ModelVertex Vertex( Vector3 position, Vector3 normal ) => new()
	{
		Position = FrostbiteModelLoader.ConvertPosition( position ),
		Normal = FrostbiteModelLoader.ConvertDirection( normal ),
		Tangent = new Vector4( FrostbiteModelLoader.ConvertDirection( new Vector3( 1, 0, 0 ) ), 1 ),
		// World metres: textures repeat every 8m.
		TexCoord = new Vector2( position.x, position.z ) / 8f,
		Color = Color.White,
	};
}
