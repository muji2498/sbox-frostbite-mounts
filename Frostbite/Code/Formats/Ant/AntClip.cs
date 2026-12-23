using System;
using System.Collections.Generic;
using System.Linq;

namespace Frostbite.Ant;

// Inside the namespace so these win over s&box's global vector types.

public enum AntChannelKind { Other, Rotation, Position, Scale }

public sealed class AntChannel
{
	public string Name;
	public AntChannelKind Kind;
	public Rotation[] Rotations; // per key, bone-local
	public Vector3[] Positions;    // per key, bone-local, meters
}

public sealed class AntClip
{
	public string Name;
	public float Fps = 30;
	public bool Additive;
	public int[] KeyTimes = Array.Empty<int>();
	public List<AntChannel> Channels { get; } = new();

	// An additive clip layered over this one's first OverlayFrames frames.
	public AntClip Overlay;
	public int OverlayFrames;

	public static AntClip Layered( string name, AntClip baseClip, AntClip overlay, int frames )
	{
		var clip = new AntClip { Name = name, Fps = baseClip?.Fps ?? overlay.Fps, Additive = baseClip?.Additive ?? false, Overlay = overlay, OverlayFrames = frames };
		if ( baseClip is not null ) clip.Channels.AddRange( baseClip.Channels );
		// The base's channels are indexed by its keys, so keep them.
		clip.KeyTimes = baseClip is { KeyTimes.Length: > 1 } ? baseClip.KeyTimes : Enumerable.Range( 0, frames ).ToArray();
		return clip;
	}

	public int FrameCount => KeyTimes.Length == 0 ? 1 : KeyTimes[^1] + 1;
	public float Duration => FrameCount / Fps;
}

/// <summary>
/// Decodes ANT animation assets (Frame, Raw, DCT, Curve and Vbr codecs).
/// </summary>
public static class AntDecoder
{
	public static AntClip Decode( AntObject anim, IReadOnlyList<(string Name, AntChannelKind Kind)> channels, float fps )
	{
		var clip = new AntClip { Name = TrimName( anim.Name ), Fps = fps > 0 ? fps : 30, Additive = anim.Get( "Additive", false ) };

		switch ( anim.Type )
		{
			case "FrameAnimationAsset": DecodeFrame( anim, channels, clip ); break;
			case "RawAnimationAsset": DecodeRaw( anim, channels, clip ); break;
			case "DctAnimationAsset": DecodeDct( anim, channels, clip ); break;
			case "CurveAnimationAsset": DecodeCurve( anim, channels, clip ); break;
			case "VbrAnimationAsset" when VbrChannels.Read( anim ) is { } vbr:
				clip.KeyTimes = vbr.KeyTimes;
				Assign( clip, channels, vbr.KeyTimes.Length, vbr.Rotations, vbr.Vectors, vbr.Value );
				break;
			default: return null;
		}
		return clip;
	}

	public static string TrimName( string name ) => name is null ? "" : name.EndsWith( " Anim", StringComparison.Ordinal ) ? name[..^5] : name;

	// Frame: a single pose, quats and vec3s as 4 floats each.

	static void DecodeFrame( AntObject anim, IReadOnlyList<(string Name, AntChannelKind Kind)> channels, AntClip clip )
	{
		var data = anim["Data"] as float[] ?? Array.Empty<float>();
		int quats = anim.Get( "QuatCount", 0 ), vecs = anim.Get( "Vec3Count", 0 );
		clip.KeyTimes = new[] { 0 };

		var q = new Vector4[quats];
		var v = new Vector4[vecs];
		for ( int i = 0; i < quats && i * 4 + 3 < data.Length; i++ ) q[i] = new Vector4( data[i * 4], data[i * 4 + 1], data[i * 4 + 2], data[i * 4 + 3] );
		int vb = quats * 4;
		for ( int i = 0; i < vecs && vb + i * 4 + 2 < data.Length; i++ ) v[i] = new Vector4( data[vb + i * 4], data[vb + i * 4 + 1], data[vb + i * 4 + 2], 0 );

		Assign( clip, channels, 1, quats, vecs, ( key, dof ) => dof < quats ? q[dof] : v[dof - quats] );
	}

	// Raw: per key, quats then vec3s, 4 floats each.

	static void DecodeRaw( AntObject anim, IReadOnlyList<(string Name, AntChannelKind Kind)> channels, AntClip clip )
	{
		if ( anim["ChannelIndices"] is ushort[] storage )
		{
			DecodeIndexedRaw( anim, channels, storage, clip );
			return;
		}

		var data = anim["Data"] as float[] ?? Array.Empty<float>();
		int keys = anim.Get( "NumKeys", 1 ), quats = anim.Get( "QuatCount", 0 ), vecs = anim.Get( "Vec3Count", 0 );
		clip.KeyTimes = KeyTimes( anim, keys );
		int stride = quats * 4 + vecs * 4; // vec3s are padded to 4 floats

		Assign( clip, channels, keys, quats, vecs, ( key, dof ) =>
		{
			int b = key * stride;
			if ( dof < quats )
			{
				int o = b + dof * 4;
				return o + 3 < data.Length ? new Vector4( data[o], data[o + 1], data[o + 2], data[o + 3] ) : new Vector4( 0, 0, 0, 1 );
			}
			int p = b + quats * 4 + (dof - quats) * 4;
			return p + 2 < data.Length ? new Vector4( data[p], data[p + 1], data[p + 2], 0 ) : Vector4.Zero;
		} );
	}

	// Indexed raw (Frostbite 2017): each channel says where its values are stored. The animated values come key by key,
	// quats then vec3s (4 floats each) then floats (padded to a multiple of 4); the constant ones once, in the same order, after them.
	static void DecodeIndexedRaw( AntObject anim, IReadOnlyList<(string Name, AntChannelKind Kind)> channels, ushort[] storage, AntClip clip )
	{
		var data = anim["Data"] as float[] ?? Array.Empty<float>();
		var constant = anim["ConstData"] as float[] ?? Array.Empty<float>();
		int keys = Math.Max( anim.Get( "NumKeys", 1 ), 1 );
		int quats = anim.Get( "QuatCount", 0 ), vecs = anim.Get( "Vec3Count", 0 ), floats = anim.Get( "FloatCount", 0 );
		int constQuats = anim.Get( "ConstQuatCount", 0 ), constVecs = anim.Get( "ConstVec3Count", 0 );
		int stride = quats * 4 + vecs * 4 + (floats + 3) / 4 * 4; // each key's floats are padded to a whole 4
		int animated = quats + vecs + floats;
		clip.KeyTimes = KeyTimes( anim, keys );

		Vector4 Read( float[] from, int at, bool rotation ) => at + 3 < from.Length || (!rotation && at + 2 < from.Length)
			? new Vector4( from[at], from[at + 1], from[at + 2], rotation ? from[at + 3] : 0 )
			: rotation ? new Vector4( 0, 0, 0, 1 ) : Vector4.Zero;

		for ( int dof = 0; dof < channels.Count && dof < storage.Length; dof++ )
		{
			var (name, kind) = channels[dof];
			int at = storage[dof];
			bool rotation;
			Func<int, Vector4> value;
			if ( at < quats ) { rotation = true; value = k => Read( data, k * stride + at * 4, true ); }
			else if ( at < quats + vecs ) { rotation = false; value = k => Read( data, k * stride + quats * 4 + (at - quats) * 4, false ); }
			else if ( at < animated ) continue; // a float curve
			else if ( at < animated + constQuats ) { rotation = true; int c = (at - animated) * 4; value = _ => Read( constant, c, true ); }
			else if ( at < animated + constQuats + constVecs ) { rotation = false; int c = constQuats * 4 + (at - animated - constQuats) * 4; value = _ => Read( constant, c, false ); }
			else continue;

			if ( rotation ? kind is not (AntChannelKind.Rotation or AntChannelKind.Other) : kind != AntChannelKind.Position ) continue;
			var channel = new AntChannel { Name = name, Kind = rotation ? AntChannelKind.Rotation : AntChannelKind.Position };
			if ( rotation ) channel.Rotations = new Rotation[keys];
			else channel.Positions = new Vector3[keys];
			for ( int k = 0; k < keys; k++ )
			{
				var v = value( k );
				if ( rotation )
				{
					var q = new Rotation( v.x, v.y, v.z, v.w );
					channel.Rotations[k] = q.LengthSquared() > 1e-8f ? q.Normal : Rotation.Identity;
				}
				else channel.Positions[k] = new Vector3( v.x, v.y, v.z );
			}
			clip.Channels.Add( channel );
		}
	}

	// DCT: blocks of 8 keys, each DOF a 4-wide vector of quantized coefficients.

	static void DecodeDct( AntObject anim, IReadOnlyList<(string Name, AntChannelKind Kind)> channels, AntClip clip )
	{
		var data = anim["Data"] as byte[] ?? Array.Empty<byte>();
		int keys = anim.Get( "NumKeys", 0 );
		int quats = anim.Get( "NumQuats", 0 ), vecs = anim.Get( "NumVec3", 0 ), floatVecs = anim.Get( "NumFloatVec", 0 );
		int dofs = quats + vecs + floatVecs;
		var desc = anim["DofTableDescBytes"] as byte[] ?? Array.Empty<byte>();
		var widths = anim["BitsPerSubblock"] as ushort[] ?? Array.Empty<ushort>();
		var baseX = anim["DeltaBaseX"] as short[] ?? Array.Empty<short>();
		var baseY = anim["DeltaBaseY"] as short[] ?? Array.Empty<short>();
		var baseZ = anim["DeltaBaseZ"] as short[] ?? Array.Empty<short>();
		var baseW = anim["DeltaBaseW"] as short[] ?? Array.Empty<short>();
		float multBlock = Math.Max( 1, anim.Get( "QuantizeMultBlock", 1 ) );
		float multSub = anim.Get( "QuantizeMultSubblock", 0 );
		int catchAll = anim.Get( "CatchAllBitCount", 0 );
		clip.KeyTimes = KeyTimes( anim, keys );

		var subCount = new int[dofs];
		var widthStart = new int[dofs];
		for ( int d = 0, s = 0; d < dofs; d++ )
		{
			subCount[d] = d < desc.Length ? desc[d] >> 4 : 0;
			widthStart[d] = s;
			s += subCount[d];
		}

		var mult = new float[8];
		for ( int i = 0; i < 8; i++ ) mult[i] = (multSub * 0.1f * i + 1f) / multBlock;
		var basis = new float[8, 8];
		for ( int s = 0; s < 8; s++ )
			for ( int i = 0; i < 8; i++ )
				basis[s, i] = (i == 0 ? 0.25f : 0.5f) * MathF.Cos( (2 * s + 1) * i * MathF.PI / 16f );

		var bits = new BitReader( data );
		int blocks = (keys + 7) / 8;
		var values = new Vector4[keys * dofs];
		var coef = new Vector4[8];

		for ( int b = 0; b < blocks; b++ )
		{
			for ( int d = 0; d < dofs; d++ )
			{
				Array.Clear( coef );
				int first = 0;
				int slot = 0;
				if ( b == 0 ) { first = 1; slot = 1; } // block 0's DC coefficient is the delta base

				for ( int j = first; j < subCount[d] && slot < 8; j++, slot++ )
				{
					int wi = widthStart[d] + j;
					ushort w = wi < widths.Length ? widths[wi] : (ushort)0;
					int Width( int nibble ) => nibble == 15 ? catchAll : nibble;
					float x = bits.Signed( Width( (w >> 12) & 0xF ) );
					float y = bits.Signed( Width( (w >> 8) & 0xF ) );
					float z = bits.Signed( Width( (w >> 4) & 0xF ) );
					float ww = bits.Signed( Width( w & 0xF ) );
					coef[slot] = new Vector4( x, y, z, ww );
				}

				coef[0] += new Vector4( At( baseX, d ), At( baseY, d ), At( baseZ, d ), At( baseW, d ) );

				for ( int s = 0; s < 8; s++ )
				{
					int key = b * 8 + s;
					if ( key >= keys ) break;
					var sum = Vector4.Zero;
					for ( int i = 0; i < 8; i++ ) sum += coef[i] * (mult[i] * basis[s, i]);
					values[key * dofs + d] = sum;
				}
			}
		}

		Assign( clip, channels, keys, quats, vecs, ( key, dof ) => values[key * dofs + dof] );
	}

	// Curve: per-scalar tracks, 4 slots a DOF; rotations are Euler angles.

	// Rotations are Euler angles in radians, composed Z * Y * X.
	static void DecodeCurve( AntObject anim, IReadOnlyList<(string Name, AntChannelKind Kind)> channels, AntClip clip )
	{
		int rots = anim.Get( "NumRotations", 0 ), vecs = anim.Get( "NumVectors", 0 ), floats = anim.Get( "NumFloats", 0 );
		var keyTimes = anim["Keys"] as ushort[] ?? Array.Empty<ushort>();
		var values = anim["Values"] as float[] ?? Array.Empty<float>();
		var consts = anim["Consts"] as float[] ?? Array.Empty<float>();
		var constOffsets = anim["ConstOffsets"] as ushort[] ?? Array.Empty<ushort>();
		var channelOffsets = anim["ChannelOffsets"] as ushort[] ?? Array.Empty<ushort>();
		var blocks = (anim["KeysBlocks"] as object[] ?? Array.Empty<object>()).OfType<AntObject>().ToList();
		var groups = (anim["ChannelGroups"] as object[] ?? Array.Empty<object>()).OfType<AntObject>().ToList();

		int keys = Math.Max( keyTimes.Length, 1 );
		clip.KeyTimes = keyTimes.Length > 0 ? keyTimes.Select( k => (int)k ).ToArray() : new[] { 0 };

		int slots = (rots + vecs + floats) * 4;
		var scalars = new float[keys, slots];
		for ( int i = 0; i < constOffsets.Length && i < consts.Length; i++ )
			if ( constOffsets[i] < slots )
				for ( int k = 0; k < keys; k++ ) scalars[k, constOffsets[i]] = consts[i];

		if ( blocks.Count == 0 ) blocks.Add( null );
		int firstKey = 0, groupIndex = 0, channel = 0, value = 0;
		foreach ( var block in blocks )
		{
			int blockKeys = block?.Get( "KeysCount", keys ) ?? keys;
			int blockGroups = block?.Get( "NumChannelGroups", groups.Count ) ?? groups.Count;
			int blockChannelStart = channel;
			for ( int g = 0; g < blockGroups && groupIndex < groups.Count; g++, groupIndex++ )
			{
				int groupKeys = Math.Min( groups[groupIndex].Get( "NumKeys", blockKeys ), blockKeys );
				int groupChannels = groups[groupIndex].Get( "NumChannels", 0 );
				for ( int k = 0; k < groupKeys; k++ )
					for ( int c = 0; c < groupChannels; c++ )
					{
						int slot = channel + c < channelOffsets.Length ? channelOffsets[channel + c] : -1;
						float v = value < values.Length ? values[value] : 0;
						value++;
						if ( slot >= 0 && slot < slots && firstKey + k < keys ) scalars[firstKey + k, slot] = v;
					}
				// A group with fewer keys than its block holds its last value.
				for ( int k = groupKeys; k < blockKeys && groupKeys > 0; k++ )
					for ( int c = 0; c < groupChannels; c++ )
					{
						int slot = channel + c < channelOffsets.Length ? channelOffsets[channel + c] : -1;
						if ( slot >= 0 && slot < slots && firstKey + k < keys ) scalars[firstKey + k, slot] = scalars[firstKey + groupKeys - 1, slot];
					}
				channel += groupChannels;
			}
			firstKey += blockKeys;
			// Later blocks reuse the same channels for their own keys.
			if ( blocks.Count > 1 ) channel = blockChannelStart;
		}

		Assign( clip, channels, keys, rots, vecs, ( key, dof ) =>
		{
			int b = dof * 4;
			var v = new Vector3( scalars[key, b], scalars[key, b + 1], scalars[key, b + 2] );
			if ( dof >= rots ) return new Vector4( v, 0 );
			var q = FrostbiteMath.FromAxisRadians( new Vector3( 0, 0, 1 ), v.z ) * FrostbiteMath.FromAxisRadians( new Vector3( 0, 1, 0 ), v.y ) * FrostbiteMath.FromAxisRadians( new Vector3( 1, 0, 0 ), v.x );
			return new Vector4( q.x, q.y, q.z, q.w );
		} );
	}

	static float At( short[] a, int i ) => i < a.Length ? a[i] : 0;

	static int[] KeyTimes( AntObject anim, int keys )
	{
		var times = anim["KeyTimes"] switch
		{
			ushort[] u => u.Select( x => (int)x ).ToArray(),
			short[] s => s.Select( x => (int)(ushort)x ).ToArray(),
			_ => null,
		};
		if ( times is null || times.Length < keys ) times = Enumerable.Range( 0, Math.Max( keys, 1 ) ).ToArray();
		return times.Take( Math.Max( keys, 1 ) ).ToArray();
	}

	// The first quats are rotations, the next vecs positions.
	static void Assign( AntClip clip, IReadOnlyList<(string Name, AntChannelKind Kind)> channels, int keys, int quats, int vecs, Func<int, int, Vector4> value )
	{
		keys = Math.Max( keys, 1 );
		for ( int dof = 0; dof < quats + vecs && dof < channels.Count; dof++ )
		{
			var (name, kind) = channels[dof];
			bool rotation = dof < quats;
			if ( rotation && kind != AntChannelKind.Rotation && kind != AntChannelKind.Other ) continue;
			if ( !rotation && kind != AntChannelKind.Position ) continue;

			var channel = new AntChannel { Name = name, Kind = rotation ? AntChannelKind.Rotation : AntChannelKind.Position };
			if ( rotation ) channel.Rotations = new Rotation[keys];
			else channel.Positions = new Vector3[keys];

			for ( int k = 0; k < keys; k++ )
			{
				var v = value( k, dof );
				if ( rotation )
				{
					var q = new Rotation( v.x, v.y, v.z, v.w );
					channel.Rotations[k] = q.LengthSquared() > 1e-8f ? q.Normal : Rotation.Identity;
				}
				else channel.Positions[k] = new Vector3( v.x, v.y, v.z );
			}
			clip.Channels.Add( channel );
		}
	}

	sealed class BitReader( byte[] data )
	{
		long _pos;

		public int Signed( int n )
		{
			if ( n <= 0 ) return 0;
			long v = 0;
			for ( int i = 0; i < n; i++ )
			{
				long p = _pos++;
				int bit = (p >> 3) < data.Length ? (data[p >> 3] >> (7 - (int)(p & 7))) & 1 : 0;
				v = (v << 1) | (long)bit;
			}
			if ( (v & (1L << (n - 1))) != 0 ) v -= 1L << n;
			return (int)v;
		}

		public long Position => _pos;
	}
}
