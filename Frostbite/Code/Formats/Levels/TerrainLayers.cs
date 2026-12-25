using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Frostbite.Dxbc;

namespace Frostbite.Levels;

/// <summary>
/// What a terrain's ground is drawn from: its layers, lowest first, each drawn over those below as far as its mask says. The game
/// has a shader for each set of layers that meet somewhere; a layer looks the same in them all.
/// </summary>
public sealed class TerrainLayers
{
	/// <summary>A layer as one of the game's shaders draws it, its nodes that shader's.</summary>
	public sealed record Look( TerrainLayerPass Pass, int Cover, int[] Values );

	/// <summary>
	/// A layer's look, and what replaces it close to the camera (<see cref="TerrainLayerPass.IsNear"/>), where there's any more to see. The
	/// near shaders draw the ground at any distance, from the far look, but some give it a smoothness of their own.
	/// <paramref name="Reach"/> is how far from the camera the near look still shows, in metres.
	/// </summary>
	public sealed record Layer( int Index, Look Far, Look Near, float Reach, float? Smoothness );

	public List<Layer> Layers { get; } = new();

	/// <summary>One of the shaders a terrain's sets of layers are drawn with, and the layers whose masks it's given.</summary>
	public readonly record struct Combination( string Shader, byte[] Masks, bool Near )
	{
		/// <summary>The layers it draws, which its name lists.</summary>
		public byte[] Layers => System.Text.RegularExpressions.Regex.Match( Shader, @"__((?:\d+M[A-Z]*_?)+)__" ).Groups[1].Value
			.Split( '_', StringSplitOptions.RemoveEmptyEntries ).Select( l => byte.Parse( l.AsSpan( 0, l.IndexOf( 'M' ) ), NumberStyles.None, CultureInfo.InvariantCulture ) ).ToArray();
	}

	/// <summary>
	/// One of the shaders that say how thickly things grow on a set of layers that meet: the layers whose masks it's given, and those it
	/// answers for, in its order.
	/// </summary>
	public readonly record struct Growth( string Shader, byte[] Layers, byte[] Masks, byte[] Outputs );

	/// <summary>Null where the source doesn't keep a terrain's shaders, or none of them can be read.</summary>
	public static TerrainLayers Read( AssetDatabase db, string terrainName, string levelName )
	{
		var terrain = db.GetPartition( terrainName )?.Root;
		if ( db.Formats.Materials is not { ReadsShaderGraphs: true } materials || terrain?["TerrainLayerCombinationsResource"] is not ulong rid || !db.ResByRid.TryGetValue( rid, out var res ) ) return null;
		materials.LoadShaders( db, levelName );

		var passes = Combinations( db.GetResData( res ) )
			.Select( c => (c.Near, Pass: materials.TerrainPass( db, c.Shader, c.Near ) is { } pass ? TerrainLayerPass.Read( pass, c.Layers, c.Masks, out _ ) : null) )
			.Where( p => p.Pass is not null ).ToList();
		var far = Looks( passes.Where( p => !p.Near ).Select( p => p.Pass ), false );
		var near = Looks( passes.Where( p => p.Near ).Select( p => p.Pass ), true );

		var result = new TerrainLayers();
		foreach ( var (index, look) in far.OrderBy( f => f.Key ) )
		{
			var close = near.GetValueOrDefault( index );
			float reach = close is null ? 0 : ReachOf( close );
			result.Layers.Add( new Layer( index, look, reach > 0 ? close : null, reach, close is null ? null : SmoothnessOf( close ) ) );
		}
		return result.Layers.Count > 0 ? result : null;
	}

	/// <summary>The shaders a terrain's layer combinations resource names, each once.</summary>
	public static List<Combination> Combinations( byte[] data ) => Combinations( data, out _ );

	/// <summary>The same, with those for what grows on each set of layers.</summary>
	public static List<Combination> Combinations( byte[] data, out List<Growth> growths )
	{
		using var reader = new BinaryReader( new MemoryStream( data ) );
		string Text()
		{
			var text = new StringBuilder();
			for ( byte c; (c = reader.ReadByte()) != 0; ) text.Append( (char)c );
			return text.ToString();
		}
		byte[] Bytes() => reader.ReadBytes( reader.ReadInt32() );

		growths = new();
		var grown = new HashSet<string>();
		var found = new Dictionary<string, Combination>();
		Text(); // the shader for ground without layers
		reader.ReadByte(); // whether it can be blown up
		for ( int sets = reader.ReadInt32(); sets > 0; sets-- )
		{
			var layers = Bytes();
			int count = reader.ReadInt32();
			reader.ReadByte(); // the last level its masks are made at
			for ( ; count > 0; count-- )
			{
				var (masks, outputs, shader) = (Bytes(), Bytes(), Text());
				reader.ReadByte(); // level
				if ( shader.Length > 0 && grown.Add( shader ) ) growths.Add( new Growth( shader, layers, masks, outputs ) );
			}
			for ( count = reader.ReadInt32(); count > 0; count-- )
			{
				reader.ReadInt32(); // whether it draws them all, the first of them or more over those
				var masks = Bytes();
				var shader = Text();
				found.TryAdd( shader, new Combination( shader, masks, false ) );
			}
			for ( count = reader.ReadInt32(); count > 0; count-- )
			{
				var masks = Bytes();
				var shader = Text();
				reader.ReadInt16(); // its level, and how many of its layers it draws without the far look
				found.TryAdd( shader, new Combination( shader, masks, true ) );
			}
		}
		return found.Values.ToList();
	}

	// Places looks are compared at, and the far look a near one is laid over there.
	static readonly Vector3[] Places = { new( 31.4f, 12, 77.3f ), new( 120.7f, 30, 9.1f ), new( 4.6f, 8, 163.9f ) };
	static readonly float[] FarLook = { 0.3f, 0.5f, 0.4f, 0.55f, 0.2f, 0.95f, 0.45f, 0.5f };
	const int FarSmoothness = 6;
	static readonly Vector3 Above = new( 1, 1.5f, 1 );

	// Each layer's look, by its index. Its shaders agree on it but for a few that leave something out: it's the one most have.
	static Dictionary<int, Look> Looks( IEnumerable<TerrainLayerPass> passes, bool near )
	{
		var kinds = new Dictionary<int, List<(float[] Seen, bool Plain, List<Look> Looks)>>();
		foreach ( var pass in passes )
			foreach ( var layer in pass.Layers )
			{
				var look = new Look( pass, layer.Cover, layer.Look );
				var seen = Places.SelectMany( ( at, i ) => Evaluate( look, 0.3f * (i + 1), FarLook, at, at + Above * 8 ) ).ToArray();
				// Near, one that reads nothing only hides what's below it.
				bool plain = near && !pass.Expressions.Reach( layer.Look ).Any( x => pass.Expressions.Nodes[x].Reads );
				if ( !kinds.TryGetValue( layer.Index, out var known ) ) kinds[layer.Index] = known = new();
				int same = known.FindIndex( k => (k.Looks[0].Cover < 0) == (look.Cover < 0) && k.Seen.Zip( seen, ( a, b ) => MathF.Abs( a - b ) ).All( d => d < Alike ) );
				if ( same >= 0 ) known[same].Looks.Add( look );
				else known.Add( (seen, plain, new() { look }) );
			}
		// How it covers what's under it shows only where it isn't the lowest.
		return kinds.ToDictionary( k => k.Key, k => k.Value.OrderBy( x => x.Plain ).ThenBy( x => x.Looks[0].Cover < 0 ).ThenByDescending( x => x.Looks.Count ).First()
			.Looks.MinBy( l => l.Pass.Expressions.Reach( l.Values ).Count ) );
	}

	const float Alike = 0.02f;

	/// <summary>
	/// What a look comes to at a place: its cover, 1 without one, then its values. The textures it reads hold noise.
	/// </summary>
	public static float[] Evaluate( Look look, float mask, float[] far, Vector3 place, Vector3 camera )
	{
		var values = Evaluate( look.Pass, Math.Max( look.Values.Max(), look.Cover ), _ => mask, far, place, camera );
		return look.Values.Select( x => values[x] ).Prepend( look.Cover < 0 ? 1 : values[look.Cover] ).ToArray();
	}

	/// <summary>The same of all a pass's layers together, from the masks it's given.</summary>
	public static float[] EvaluateWhole( TerrainLayerPass pass, float[] masks, float[] far, Vector3 place, Vector3 camera )
	{
		var values = Evaluate( pass, pass.Whole.Max(), channel => masks[channel], far, place, camera );
		return pass.Whole.Select( x => values[x] ).ToArray();
	}

	/// <summary>
	/// A layer's colour as a whole, linear, by what each of its textures' channels come to (<paramref name="means"/>), under a colour laid
	/// over the ground.
	/// </summary>
	public static Vector3 ColorOf( Layer layer, Vector3 over, Func<string, float[]> means )
	{
		var (pass, values) = (layer.Far.Pass, layer.Far.Values);
		var found = pass.Textures.ToDictionary( t => t.Key, t => means( t.Value ) );
		var v = Evaluate( pass, values.Max(), _ => 1, FarLook, over, Places[0], Places[0] + Above * 8, ( register, _, _, _, channel ) => found.GetValueOrDefault( register )?[channel] ?? 0 );
		float Share( int value ) => float.IsFinite( v[value] ) ? Math.Clamp( v[value], 0, 1 ) : 0;
		return new Vector3( Share( values[0] ), Share( values[1] ), Share( values[2] ) );
	}

	static float[] Evaluate( TerrainLayerPass pass, int upTo, Func<int, float> mask, float[] far, Vector3 place, Vector3 camera ) =>
		Evaluate( pass, upTo, mask, far, new Vector3( 0.5f, 0.5f, 0.5f ), place, camera, ( register, u, v, _, channel ) => Noise( pass.Textures.GetValueOrDefault( register ) ?? "", u, v, channel ) );

	static float[] Evaluate( TerrainLayerPass pass, int upTo, Func<int, float> mask, float[] far, Vector3 over, Vector3 place, Vector3 camera, Func<int, float, float, float, int, float> texture ) => pass.Expressions.Evaluate( ( register, channel ) => register switch
	{
		TerrainLayerPass.MaskRegister => mask( channel ),
		TerrainLayerPass.FarRegister => far[channel],
		TerrainLayerPass.TintRegister => Component( over, channel ),
		TerrainLayerPass.WorldRegister => Component( place, channel ),
		TerrainLayerPass.SlopeRegister => channel == 0 ? 0.35f : -0.2f,
		Sm4Expressions.CameraRegister => Component( camera, channel ),
		_ => 0,
	}, texture, upTo );

	static float Component( Vector3 v, int channel ) => channel == 0 ? v.x : channel == 1 ? v.y : v.z;

	/// <summary>A value from 0 to 1 for a place in a texture, the same whenever it's read there.</summary>
	public static float Noise( string texture, float u, float v, int channel )
	{
		uint h = 2166136261;
		void Mix( uint x ) => h = (h ^ x) * 16777619;
		foreach ( char c in texture ) Mix( c );
		Mix( (uint)BitConverter.SingleToInt32Bits( MathF.Round( u, 3 ) ) );
		Mix( (uint)BitConverter.SingleToInt32Bits( MathF.Round( v, 3 ) ) );
		Mix( (uint)channel * 77 );
		h = (h ^ h >> 15) * 2246822519;
		h ^= h >> 13;
		return (h & 0xFFFF) / 65535f;
	}

	// Near looks are taken to fade by here, or not at all.
	const float Furthest = 300;

	static float[] Beyond( Look look, float[] far, Vector3 place ) => Evaluate( look, 1, far, place, place + Above.Normal * Furthest * 10 );

	// The smoothness a near look gives the ground where it shows nothing else; null when that's the far look's.
	static float? SmoothnessOf( Look look )
	{
		var smoother = FarLook.ToArray();
		smoother[FarSmoothness] = 1 - smoother[FarSmoothness];
		float given = Beyond( look, FarLook, Places[0] )[^1];
		return MathF.Abs( given - Beyond( look, smoother, Places[0] )[^1] ) < Alike ? Math.Clamp( given, 0, 1 ) : null;
	}

	// How far from the camera a near look still shows anything but the far one, in steps; without end for one that doesn't fade.
	static float ReachOf( Look look )
	{
		const float Step = 5;
		var normal = new Vector3( FarLook[3] * 2 - 1, FarLook[5] * 2 - 1, FarLook[7] * 2 - 1 );
		bool Shows( Vector3 place, float distance, float smoothness )
		{
			var close = Evaluate( look, 1, FarLook, place, place + Above.Normal * distance );
			for ( int k = 0; k < 3; k++ ) if ( MathF.Abs( close[k + 1] - FarLook[k] * FarLook[k] ) > Alike / 2 ) return true;
			return (new Vector3( close[4], close[5], close[6] ).Normal - normal.Normal).Length > Alike || MathF.Abs( close[^1] - smoothness ) > Alike / 2;
		}
		float smoothness = Beyond( look, FarLook, Places[0] )[^1];
		if ( Places.Any( p => Shows( p, Furthest * 10, smoothness ) ) ) return float.PositiveInfinity;
		for ( float at = Furthest; at > 0; at -= Step )
			if ( Places.Any( p => Shows( p, at - Step, smoothness ) ) ) return at;
		return 0;
	}
}
