using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Dxbc;
using Frostbite.Resources;

namespace Frostbite.Levels;

/// <summary>
/// How thickly things grow on each of a terrain's layers, as the game's shaders work it out from the layers' masks: less under the layers
/// over it, patchy where its shader breaks it up with a texture, and not at all under the decals that say so.
/// </summary>
public sealed class TerrainGrowth
{
	/// <summary>
	/// A square of the ground, sampled in rows: how thickly things grow on a layer there, 0 to 1, and how much of their size they have.
	/// </summary>
	public readonly record struct Patch( float[] Mask, float[] Scale );

	readonly TerrainLayerMap _map;
	readonly List<Program> _programs = new();
	readonly List<Cover> _covers = new();
	readonly ConcurrentDictionary<(uint There, int Layer), Program> _chosen = new();

	TerrainGrowth( TerrainLayerMap map ) => _map = map;

	/// <summary>The layers anything can grow on.</summary>
	public IReadOnlyList<byte> Layers => _map.Layers;

	/// <summary>How many of the shaders for <paramref name="layers"/> can't be read, for a check of them.</summary>
	public int Unread { get; private set; }

	/// <summary>Null where the source doesn't keep the terrain's masks or shaders.</summary>
	internal static TerrainGrowth Read( AssetDatabase db, TerrainTree tree, byte[] combinations, IEnumerable<TerrainDecal> decals, IReadOnlySet<int> layers )
	{
		TerrainLayers.Combinations( combinations, out var growths );
		if ( TerrainLayerMap.Read( tree, growths.SelectMany( g => g.Layers ).Distinct(), false ) is not { } map ) return null;

		var growth = new TerrainGrowth( map );
		var textures = new Dictionary<string, Picture>( StringComparer.OrdinalIgnoreCase );
		foreach ( var from in growths.Where( g => g.Outputs.Any( o => layers.Contains( o ) ) ) )
		{
			if ( db.Formats.Materials.ScatterPass( db, from.Shader ) is { } pass && Program.Read( db, pass, from, map, textures ) is { } program ) growth._programs.Add( program );
			else growth.Unread++;
		}
		foreach ( var group in decals.Where( d => d.Scatter.Length > 0 ).GroupBy( d => d.Scatter ) )
			if ( db.Formats.Materials.ScatterPass( db, group.Key ) is { } pass && Cover.Read( db, pass, group, textures ) is { } cover ) growth._covers.Add( cover );
		return growth._programs.Count > 0 ? growth : null;
	}

	/// <summary>
	/// What grows on a square of the ground, by layer: <paramref name="side"/> samples a side, each at the middle of its part of the
	/// square. A layer that's nowhere in it is left out.
	/// </summary>
	public Dictionary<int, Patch> Over( float x, float z, float size, int side, IEnumerable<int> layers )
	{
		int count = side * side, kinds = _map.Layers.Length;
		float step = size / side;
		var masks = new float[count * kinds];
		var there = new uint[count];
		uint any = 0;
		for ( int i = 0; i < count; i++ )
			any |= there[i] = _map.At( x + (i % side + 0.5f) * step, z + (i / side + 0.5f) * step, masks.AsSpan( i * kinds, kinds ), out _ );

		var result = new Dictionary<int, Patch>();
		foreach ( int layer in layers.Distinct() )
		{
			int slot = Array.IndexOf( _map.Layers, (byte)layer );
			if ( slot < 0 || (any & 1u << slot) == 0 ) continue;
			var patch = new Patch( new float[count], new float[count] );
			foreach ( var part in Enumerable.Range( 0, count ).Where( i => (there[i] & 1u << slot) != 0 ).GroupBy( i => there[i] ) )
				For( part.Key, layer )?.Run( layer, part.ToArray(), masks, kinds, x, z, step, side, patch );
			if ( patch.Mask.Any( m => m > 0 ) ) result[layer] = patch;
		}
		if ( result.Count > 0 && _covers.Count > 0 && Covered( x, z, step, side ) is { } covered )
			foreach ( var patch in result.Values )
				for ( int i = 0; i < count; i++ ) patch.Mask[i] *= 1 - covered[i];
		return result;
	}

	// How much of each sample is under decals nothing grows through; null where none is.
	float[] Covered( float x, float z, float step, int side )
	{
		float[] covered = null;
		foreach ( var cover in _covers ) cover.Draw( x, z, step, side, ref covered );
		return covered;
	}

	// The shader for a layer where these are: the one that knows of the most of them, and of the fewest others.
	Program For( uint there, int layer ) => _chosen.GetOrAdd( (there, layer), key => _programs.Where( p => p.Outputs.Contains( (byte)key.Layer ) )
		.OrderByDescending( p => System.Numerics.BitOperations.PopCount( p.Layers & key.There ) ).ThenBy( p => System.Numerics.BitOperations.PopCount( p.Layers & ~key.There ) ).FirstOrDefault() );

	/// <summary>A texture's mips as the shaders read them, each half the one before, repeating without end.</summary>
	sealed class Picture
	{
		// As fine as any square's samples need.
		const int Finest = 256;

		readonly List<(int Width, int Height, float[] Rgba)> _mips = new();

		public static Picture Read( AssetDatabase db, string name )
		{
			if ( name is null || !db.Res.TryGetValue( name, out var res ) || db.ReadTexture( res ) is not { } header ) return null;
			if ( TextureDecoder.Decode( header, db.GetChunkData( header.ChunkId ), Finest ) is not { } image ) return null;
			if ( header.IsSrgb )
				for ( int i = 0; i < image.Rgba.Length; i++ ) if ( i % 4 != 3 ) image.Rgba[i] = TextureDecoder.SrgbToLinear( image.Rgba[i] );
			var picture = new Picture();
			picture._mips.Add( image );
			while ( picture._mips[^1] is { } last && last.Width * last.Height > 1 ) picture._mips.Add( Half( last ) );
			return picture;
		}

		static (int, int, float[]) Half( (int Width, int Height, float[] Rgba) from )
		{
			int width = Math.Max( 1, from.Width / 2 ), height = Math.Max( 1, from.Height / 2 );
			var rgba = new float[width * height * 4];
			for ( int y = 0; y < height; y++ )
				for ( int x = 0; x < width; x++ )
					for ( int c = 0; c < 4; c++ )
					{
						float At( int i, int j ) => from.Rgba[(Math.Min( y * 2 + j, from.Height - 1 ) * from.Width + Math.Min( x * 2 + i, from.Width - 1 )) * 4 + c];
						rgba[(y * width + x) * 4 + c] = (At( 0, 0 ) + At( 1, 0 ) + At( 0, 1 ) + At( 1, 1 )) / 4;
					}
			return (width, height, rgba);
		}

		/// <summary>The mip whose texels are nearest to <paramref name="step"/> apart, a share of the whole texture.</summary>
		public int MipFor( float step )
		{
			int mip = 0;
			while ( mip < _mips.Count - 1 && step * _mips[mip].Width > MathF.Sqrt( 2 ) ) mip++;
			return mip;
		}

		public float Sample( int mip, float u, float v, int channel )
		{
			var (width, height, rgba) = _mips[mip];
			if ( !float.IsFinite( u ) || !float.IsFinite( v ) ) return 0;
			(u, v) = ((u - MathF.Floor( u )) * width - 0.5f, (v - MathF.Floor( v )) * height - 0.5f);
			int x = (int)MathF.Floor( u ), y = (int)MathF.Floor( v );
			(u, v) = (u - x, v - y);
			float At( int i, int j ) => rgba[((y + j + height) % height * width + (x + i + width) % width) * 4 + channel];
			float low = At( 0, 0 ) + (At( 1, 0 ) - At( 0, 0 )) * u, high = At( 0, 1 ) + (At( 1, 1 ) - At( 0, 1 )) * u;
			return low + (high - low) * v;
		}
	}

	static Dictionary<int, Picture> Pictures( AssetDatabase db, Sm4Expressions e, IEnumerable<int> nodes, SurfacePass pass, Dictionary<string, Picture> known )
	{
		var result = new Dictionary<int, Picture>();
		foreach ( int register in nodes.Select( n => e.Nodes[n] ).Where( n => n.Reads ).Select( n => n.Register ).Distinct() )
		{
			if ( pass.Textures.GetValueOrDefault( register ) is not { } name ) continue;
			if ( !known.TryGetValue( name, out var picture ) ) known[name] = picture = Picture.Read( db, name );
			result[register] = picture;
		}
		return result;
	}

	/// <summary>One of the game's shaders for a set of layers, run over many samples at once.</summary>
	sealed class Program
	{
		// Samples worked out together.
		const int Batch = 256;

		// The shader's first two targets are how thickly things grow on each layer it answers for, the other two how much of their size they have.
		const int ScaleTarget = 2;

		public uint Layers { get; private init; }
		public byte[] Outputs { get; private init; }

		Sm4Expressions _e;
		// Its nodes in the order they're worked out, and each one's place in it.
		int[] _order;
		Dictionary<int, int> _at;
		int[] _masks;
		Dictionary<int, Picture> _textures;
		readonly ConcurrentDictionary<float, int[]> _mips = new();

		public static Program Read( AssetDatabase db, SurfacePass pass, TerrainLayers.Growth growth, TerrainLayerMap map, Dictionary<string, Picture> textures )
		{
			var shader = pass.Read();
			if ( shader is null || shader.Stage != 0 ) return null;
			var e = Sm4Expressions.Read( shader, name => TerrainLayerPass.Placed( name ) ?? (pass.Vectors.TryGetValue( name.Replace( "external_", "" ), out var v ) ? new[] { v.x, v.y, v.z, v.w }
				: shader.Variables.FirstOrDefault( x => x.Name == name ).Default) );
			if ( e.Failure is not null || growth.Outputs.Length > ScaleTarget * 4 || e.Outputs.Take( ScaleTarget * 2 ).Any( o => o is null ) ) return null;

			var names = shader.Textures.ToDictionary( t => t.Register, t => t.Name );
			var place = shader.Inputs.FirstOrDefault( i => i is { Name: "TEXCOORD", Index: 0 } );
			int? Given( int id )
			{
				var n = e.Nodes[id];
				if ( n.Op == ScalarOp.Input && n.Register >= 0 ) return n.Register == place?.Register && n.Channel < 2 ? e.Input( TerrainLayerPass.WorldRegister, n.Channel * 2 ) : e.Zero;
				if ( !n.Reads || pass.Textures.ContainsKey( n.Register ) ) return null;
				// The engine's own textures hold nothing else: no crater is blown in the ground.
				return names.GetValueOrDefault( n.Register ) == TerrainLayerPass.Mask && n.Channel == 0 && e.IsConst( n.A ) ? e.Input( TerrainLayerPass.MaskRegister, (int)e.Nodes[n.A].Value ) : e.Zero;
			}
			var roots = e.Replace( e.Outputs.Take( ScaleTarget * 2 ).SelectMany( o => o ).ToArray(), Given );
			var order = e.Reach( roots ).OrderBy( n => n ).ToArray();
			if ( order.Any( n => e.Nodes[n].Op == ScalarOp.Unknown ) ) return null;
			uint Bit( byte layer ) => Array.IndexOf( map.Layers, layer ) is >= 0 and var slot ? 1u << slot : 0;
			return new Program
			{
				Layers = growth.Layers.Aggregate( 0u, ( all, layer ) => all | Bit( layer ) ), Outputs = growth.Outputs, _e = e, _order = order,
				_at = order.Select( ( node, i ) => (node, i) ).ToDictionary( n => n.node, n => n.i ), _roots = roots,
				_masks = growth.Masks.Select( m => Array.IndexOf( map.Layers, m ) ).ToArray(), _textures = Pictures( db, e, order, pass, textures ),
			};
		}

		int[] _roots;

		public void Run( int layer, int[] samples, float[] masks, int kinds, float x, float z, float step, int side, Patch into )
		{
			int output = Array.IndexOf( Outputs, (byte)layer );
			int mask = _at[_roots[output]], scale = _at[_roots[ScaleTarget * 4 + output]];
			var mips = _mips.GetOrAdd( step, MipsFor );
			var values = new float[_order.Length * Batch];
			for ( int start = 0; start < samples.Length; start += Batch )
			{
				int count = Math.Min( Batch, samples.Length - start );
				Work( values, count, ( i, axis ) => samples[start + i] is var s && axis == 0 ? x + (s % side + 0.5f) * step : z + (s / side + 0.5f) * step,
					( i, channel ) => _masks[channel] is >= 0 and var slot ? masks[samples[start + i] * kinds + slot] : 0, mips );
				for ( int i = 0; i < count; i++ )
				{
					into.Mask[samples[start + i]] = Share( values[mask * Batch + i] );
					into.Scale[samples[start + i]] = Share( values[scale * Batch + i] );
				}
			}
		}

		static float Share( float v ) => v >= 0 ? MathF.Min( v, 1 ) : 0;

		// The mip each of its reads of a texture takes for samples this far apart.
		int[] MipsFor( float step )
		{
			var values = new float[_order.Length * Batch];
			Work( values, 3, ( i, axis ) => i == axis + 1 ? step : 0, ( _, _ ) => 0.5f, new int[_order.Length] );
			var mips = new int[_order.Length];
			for ( int k = 0; k < _order.Length; k++ )
			{
				var n = _e.Nodes[_order[k]];
				if ( !n.Reads || _textures.GetValueOrDefault( n.Register ) is not { } texture ) continue;
				float Moved( int node, int i ) => values[_at[node] * Batch + i] - values[_at[node] * Batch];
				float Far( int i ) => new Vector2( Moved( n.A, i ), Moved( n.B, i ) ).Length;
				mips[k] = texture.MipFor( MathF.Max( Far( 1 ), Far( 2 ) ) );
			}
			return mips;
		}

		void Work( float[] values, int count, Func<int, int, float> place, Func<int, int, float> mask, int[] mips )
		{
			for ( int k = 0; k < _order.Length; k++ )
			{
				var n = _e.Nodes[_order[k]];
				var to = values.AsSpan( k * Batch, count );
				int arity = Sm4Expressions.Arity( n.Op );
				Span<float> Of( int node ) => values.AsSpan( _at[node] * Batch, count );
				var a = arity > 0 ? Of( n.A ) : default;
				var b = arity > 1 ? Of( n.B ) : default;
				var c = arity > 2 ? Of( n.C ) : default;
				if ( n.Op == ScalarOp.Const ) to.Fill( n.Value );
				else if ( n.Op == ScalarOp.Input )
					for ( int i = 0; i < count; i++ ) to[i] = n.Register == TerrainLayerPass.MaskRegister ? mask( i, n.Channel ) : n.Register == TerrainLayerPass.WorldRegister ? place( i, n.Channel / 2 ) : 0;
				else if ( n.Reads )
				{
					var texture = _textures.GetValueOrDefault( n.Register );
					for ( int i = 0; i < count; i++ ) to[i] = texture?.Sample( mips[k], a[i], b[i], n.Channel ) ?? 0;
				}
				else
					for ( int i = 0; i < count; i++ ) to[i] = Sm4Expressions.Fold( n.Op, a[i], arity > 1 ? b[i] : 0, arity > 2 ? c[i] : 0 );
			}
		}
	}

	/// <summary>Decals things don't grow through, drawn from above by the shader that says how much of each they keep off.</summary>
	sealed class Cover
	{
		// The side of the squares its triangles are listed by, in metres.
		const float Square = 64;

		Sm4Expressions _e;
		int _root;
		SurfaceInputs _inputs;
		Dictionary<int, Picture> _textures;
		readonly Dictionary<(int X, int Z), List<(TerrainDecal Decal, int First)>> _triangles = new();

		public static Cover Read( AssetDatabase db, SurfacePass pass, IEnumerable<TerrainDecal> decals, Dictionary<string, Picture> textures )
		{
			var shader = pass.Read();
			if ( shader is null || shader.Stage != 0 ) return null;
			var e = Sm4Expressions.Read( shader, name => pass.Vectors.TryGetValue( name.Replace( "external_", "" ), out var v ) ? new[] { v.x, v.y, v.z, v.w } : shader.Variables.FirstOrDefault( x => x.Name == name ).Default );
			if ( e.Failure is not null || e.Outputs[0] is null ) return null;
			var cover = new Cover { _e = e, _root = e.Outputs[0][0], _inputs = pass.Inputs, _textures = Pictures( db, e, e.Reach( e.Outputs[0] ), pass, textures ) };
			foreach ( var decal in decals )
				for ( int i = 0; i + 2 < decal.Indices.Length; i += 3 )
				{
					var (a, b, c) = (decal.Vertices[decal.Indices[i]].Position, decal.Vertices[decal.Indices[i + 1]].Position, decal.Vertices[decal.Indices[i + 2]].Position);
					int Of( float at ) => (int)MathF.Floor( at / Square );
					for ( int z = Of( Math.Min( a.z, Math.Min( b.z, c.z ) ) ); z <= Of( Math.Max( a.z, Math.Max( b.z, c.z ) ) ); z++ )
						for ( int x = Of( Math.Min( a.x, Math.Min( b.x, c.x ) ) ); x <= Of( Math.Max( a.x, Math.Max( b.x, c.x ) ) ); x++ )
						{
							if ( !cover._triangles.TryGetValue( (x, z), out var list ) ) cover._triangles[(x, z)] = list = new();
							list.Add( (decal, i) );
						}
				}
			return cover;
		}

		public void Draw( float x, float z, float step, int side, ref float[] covered )
		{
			float size = step * side;
			var drawn = new HashSet<(TerrainDecal, int)>();
			for ( int j = (int)MathF.Floor( z / Square ); j * Square < z + size; j++ )
				for ( int i = (int)MathF.Floor( x / Square ); i * Square < x + size; i++ )
					if ( _triangles.TryGetValue( (i, j), out var triangles ) )
						foreach ( var triangle in triangles )
							if ( drawn.Add( triangle ) ) Draw( triangle.Decal, triangle.First, x, z, step, side, ref covered );
		}

		void Draw( TerrainDecal decal, int first, float x, float z, float step, int side, ref float[] covered )
		{
			var (a, b, c) = (decal.Vertices[decal.Indices[first]], decal.Vertices[decal.Indices[first + 1]], decal.Vertices[decal.Indices[first + 2]]);
			float area = (b.Position.x - a.Position.x) * (c.Position.z - a.Position.z) - (c.Position.x - a.Position.x) * (b.Position.z - a.Position.z);
			if ( area == 0 ) return;
			// The samples from the first to the last whose middles are within its bounds.
			int From( float at, float origin ) => Math.Max( 0, (int)MathF.Ceiling( (at - origin) / step - 0.5f ) );
			int To( float at, float origin ) => Math.Min( side - 1, (int)MathF.Floor( (at - origin) / step - 0.5f ) );
			for ( int j = From( Math.Min( a.Position.z, Math.Min( b.Position.z, c.Position.z ) ), z ), last = To( Math.Max( a.Position.z, Math.Max( b.Position.z, c.Position.z ) ), z ); j <= last; j++ )
				for ( int i = From( Math.Min( a.Position.x, Math.Min( b.Position.x, c.Position.x ) ), x ), end = To( Math.Max( a.Position.x, Math.Max( b.Position.x, c.Position.x ) ), x ); i <= end; i++ )
				{
					float atX = x + (i + 0.5f) * step, atZ = z + (j + 0.5f) * step;
					float v = ((atX - a.Position.x) * (c.Position.z - a.Position.z) - (c.Position.x - a.Position.x) * (atZ - a.Position.z)) / area;
					float w = ((b.Position.x - a.Position.x) * (atZ - a.Position.z) - (atX - a.Position.x) * (b.Position.z - a.Position.z)) / area;
					if ( v < 0 || w < 0 || v + w > 1 ) continue;
					covered ??= new float[side * side];
					covered[j * side + i] = Math.Max( covered[j * side + i], At( a, b, c, v, w, new Vector3( atX, 0, atZ ) ) );
				}
		}

		float At( in TerrainDecalVertex a, in TerrainDecalVertex b, in TerrainDecalVertex c, float v, float w, Vector3 place )
		{
			var uv = a.Uv + (b.Uv - a.Uv) * v + (c.Uv - a.Uv) * w;
			var mask = a.Mask + (b.Mask - a.Mask) * v + (c.Mask - a.Mask) * w;
			float value = _e.Evaluate( ( register, component ) => _inputs is null || !_inputs.Known.TryGetValue( (register, component), out int what ) ? 0 : what switch
			{
				ScalarProgram.Uv0 or ScalarProgram.Uv1 => uv.x,
				ScalarProgram.Uv0 + 1 or ScalarProgram.Uv1 + 1 => uv.y,
				ScalarProgram.World => place.x,
				ScalarProgram.World + 2 => place.z,
				ScalarProgram.Color => mask.x,
				ScalarProgram.Color + 1 => mask.y,
				ScalarProgram.Color + 2 => mask.z,
				ScalarProgram.Color + 3 => mask.w,
				_ => 0,
			}, ( register, s, t, _, channel ) => _textures.GetValueOrDefault( register )?.Sample( 0, s, t, channel ) ?? 0, _root )[_root];
			return value >= 0 ? MathF.Min( value, 1 ) : 0;
		}
	}
}
