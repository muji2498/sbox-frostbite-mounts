using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.IO;

namespace Frostbite.Resources;

// Inside the namespace so these win over s&box's global vector types.

public sealed class DecodedSection
{
	// Set on the index of a bone the game works out as it plays, which no skeleton asset holds.
	public const int ProceduralBone = 0x8000;

	public string MaterialName;
	public Vector3[] Positions;
	public Vector3[] Normals;
	public Vector4[] Tangents; // xyz + binormal sign
	public Vector2[] TexCoords0;
	public Vector2[] TexCoords1;
	public Vector2[] LightmapUvs; // each surface to itself, from 0 to 1
	public uint[] Colors;
	public ushort[] BoneIndices; // 4 per vertex (largest weights)
	public byte[] BoneWeights;   // 4 per vertex
	public int[] Parts;
	public int[] Indices;

	/// <summary>The same section with its second UVs first.</summary>
	public DecodedSection SwapUvs() => new()
	{
		MaterialName = MaterialName,
		Positions = Positions,
		Normals = Normals,
		Tangents = Tangents,
		TexCoords0 = TexCoords1,
		TexCoords1 = TexCoords0,
		LightmapUvs = LightmapUvs,
		Colors = Colors,
		BoneIndices = BoneIndices,
		BoneWeights = BoneWeights,
		Parts = Parts,
		Indices = Indices,
	};
}

/// <summary>
/// Decodes MeshSet vertex and index buffers.
/// </summary>
public static class MeshDecoder
{
	// VertexElementUsage
	const byte Pos = 0x01, BoneIndices = 0x02, BoneIndices2 = 0x03, BoneWeights = 0x04, BoneWeights2 = 0x05,
		Normal = 0x06, Tangent = 0x07, Binormal = 0x08, BinormalSign = 0x09, Color0 = 0x1E,
		TexCoord0 = 0x21, TexCoord1 = 0x22, LightmapUv = 0x2A, TangentSpace = 0x34;

	// VertexElementFormat
	const byte Float = 0x01, Float2 = 0x02, Float3 = 0x03, Float4 = 0x04, Half = 0x05, Half2 = 0x06, Half3 = 0x07, Half4 = 0x08,
		Byte4 = 0x0A, Byte4N = 0x0B, UByte4 = 0x0C, UByte4N = 0x0D, Short2N = 0x13, Short4N = 0x15,
		UShort2 = 0x16, UShort4 = 0x17, UShort2N = 0x18, UShort4N = 0x19, UInt = 0x20;

	/// <summary>What an element of a vertex is to a surface's shader.</summary>
	public static Dxbc.VertexUse UseOf( byte usage ) => usage switch
	{
		Pos => Dxbc.VertexUse.Position,
		BoneIndices or BoneIndices2 or BoneWeights or BoneWeights2 => Dxbc.VertexUse.Skin,
		BinormalSign => Dxbc.VertexUse.Sign,
		Normal => Dxbc.VertexUse.Normal,
		Tangent => Dxbc.VertexUse.Tangent,
		Binormal => Dxbc.VertexUse.Binormal,
		Color0 => Dxbc.VertexUse.Color,
		TexCoord0 => Dxbc.VertexUse.Uv0,
		TexCoord1 => Dxbc.VertexUse.Uv1,
		_ => Dxbc.VertexUse.Other,
	};

	/// <summary>How many bytes of a vertex each component of an element takes.</summary>
	public static int ComponentSize( byte format ) => format switch
	{
		>= Float and <= Float4 or UInt => 4,
		>= Byte4 and <= UByte4N => 1,
		_ => 2,
	};

	/// <summary>Whether a section's vertices have colours of their own.</summary>
	public static bool HasColors( MeshSetSection section ) => section.Elements?.Any( e => e.Usage == Color0 ) == true;

	public static int GetIndexSize( MeshSetLod lod )
	{
		long maxIndex = 0;
		foreach ( var s in lod.Sections )
			maxIndex = Math.Max( maxIndex, s.StartIndex + s.PrimitiveCount * 3L );
		if ( maxIndex == 0 ) return 2;
		return lod.IndexBufferSize / maxIndex >= 4 ? 4 : 2;
	}

	public static DecodedSection Decode( byte[] buffer, MeshSetLod lod, MeshSetSection section, bool? remapThroughBoneList = false )
	{
		int count = (int)section.VertexCount;
		var d = new DecodedSection
		{
			MaterialName = section.MaterialName,
			Positions = new Vector3[count],
		};

		var streamBase = new int[section.StreamStrides.Length];
		int acc = (int)section.VertexOffset;
		for ( int s = 0; s < section.StreamStrides.Length; s++ )
		{
			streamBase[s] = acc;
			acc += section.StreamStrides[s] * count;
		}

		var binormalSign = new float[count];
		bool hasBinormalSign = false;

		foreach ( var e in section.Elements )
		{
			if ( e.Usage == 0 ) continue;
			int stride = section.StreamStrides[e.StreamIndex];
			if ( stride == 0 ) continue;
			int baseOffset = streamBase[e.StreamIndex] + e.Offset;

			for ( int i = 0; i < count; i++ )
			{
				int p = baseOffset + i * stride;
				if ( p >= buffer.Length ) break;

				switch ( e.Usage )
				{
					case Pos:
						{
							d.Positions[i] = ReadPosition( buffer, p, e.Format );
							break;
						}
					case Normal:
						{
							d.Normals ??= new Vector3[count];
							var v = ReadFloat4( buffer, p, e.Format );
							d.Normals[i] = new Vector3( v.x, v.y, v.z );
							break;
						}
					case Tangent:
						{
							d.Tangents ??= new Vector4[count];
							var v = ReadFloat4( buffer, p, e.Format );
							d.Tangents[i] = new Vector4( v.x, v.y, v.z, 1 );
							break;
						}
					case BinormalSign:
						{
							var v = ReadFloat4( buffer, p, e.Format );
							if ( e.Format is Half4 or Float4 )
							{
								d.Tangents ??= new Vector4[count];
								d.Tangents[i] = new Vector4( v.x, v.y, v.z, v.w );
								binormalSign[i] = v.w;
							}
							else
							{
								binormalSign[i] = v.x;
							}
							hasBinormalSign = true;
							break;
						}
					case TangentSpace:
						{
							d.Normals ??= new Vector3[count];
							d.Tangents ??= new Vector4[count];
							Vector3 t, b, n;
							if ( e.Format == UInt )
								UnpackQuaternion( BitConverter.ToUInt32( buffer, p ), out t, out b, out n );
							else if ( e.Format == UByte4N )
								UnpackAxisAngle( new Vector4( buffer[p] / 255f, buffer[p + 1] / 255f, buffer[p + 2] / 255f, buffer[p + 3] / 255f ), out t, out b, out n );
							else
								UnpackAxisAngle( new Vector4(
									BitConverter.ToUInt16( buffer, p ) / 65535f, BitConverter.ToUInt16( buffer, p + 2 ) / 65535f,
									BitConverter.ToUInt16( buffer, p + 4 ) / 65535f, BitConverter.ToUInt16( buffer, p + 6 ) / 65535f ), out t, out b, out n );

							d.Normals[i] = n;
							float sign = Vector3.Dot( Vector3.Cross( n, t ), b ) < 0 ? -1 : 1;
							d.Tangents[i] = new Vector4( t, sign );
							break;
						}
					case TexCoord0:
						{
							d.TexCoords0 ??= new Vector2[count];
							var v = ReadFloat4( buffer, p, e.Format );
							d.TexCoords0[i] = new Vector2( v.x, v.y );
							break;
						}
					case TexCoord1:
						{
							d.TexCoords1 ??= new Vector2[count];
							var v = ReadFloat4( buffer, p, e.Format );
							d.TexCoords1[i] = new Vector2( v.x, v.y );
							break;
						}
					case LightmapUv:
						{
							d.LightmapUvs ??= new Vector2[count];
							var v = ReadFloat4( buffer, p, e.Format );
							d.LightmapUvs[i] = new Vector2( v.x, v.y );
							break;
						}
					case Color0:
						{
							d.Colors ??= new uint[count];
							if ( e.Format is UByte4N or UByte4 or Byte4N )
								d.Colors[i] = BitConverter.ToUInt32( buffer, p );
							else
							{
								var v = ReadFloat4( buffer, p, e.Format );
								d.Colors[i] = PackColor( v );
							}
							break;
						}
					case BoneIndices:
					case BoneIndices2:
						{
							d.BoneIndices ??= new ushort[count * 8];
							int o = i * 8 + (e.Usage == BoneIndices2 ? 4 : 0);
							if ( e.Format is UShort4 or UShort4N )
								for ( int k = 0; k < 4; k++ ) d.BoneIndices[o + k] = BitConverter.ToUInt16( buffer, p + k * 2 );
							else
								for ( int k = 0; k < 4; k++ ) d.BoneIndices[o + k] = buffer[p + k];
							break;
						}
					case BoneWeights:
					case BoneWeights2:
						{
							d.BoneWeights ??= new byte[count * 8];
							int o = i * 8 + (e.Usage == BoneWeights2 ? 4 : 0);
							for ( int k = 0; k < 4; k++ ) d.BoneWeights[o + k] = buffer[p + k];
							break;
						}
				}
			}
		}

		if ( hasBinormalSign && d.Tangents != null )
		{
			for ( int i = 0; i < count; i++ )
				d.Tangents[i].w = binormalSign[i] < 0 ? -1 : 1;
		}

		// Composite meshes: each vertex belongs to one part, stored in that part's space.
		if ( lod.Type == MeshType.Composite && lod.PartTransforms.Length > 0 && d.BoneIndices != null )
		{
			ApplyPartTransforms( d, lod.PartTransforms, count );
			d.Parts = new int[count];
			for ( int i = 0; i < count; i++ ) d.Parts[i] = d.BoneIndices[i * 8];
			d.BoneIndices = null;
			d.BoneWeights = null;
		}

		// Some meshes index a per-section bone list; others index the skeleton directly.
		if ( d.BoneIndices != null && section.BoneList.Length > 0 && remapThroughBoneList == true )
		{
			for ( int k = 0; k < d.BoneIndices.Length; k++ )
			{
				int b = d.BoneIndices[k];
				if ( (b & 0x8000) == 0 && b < section.BoneList.Length ) d.BoneIndices[k] = section.BoneList[b];
			}
		}

		ReduceBones( d, count );

		int indexSize = GetIndexSize( lod );
		int indexStart = (int)lod.VertexBufferSize + (int)section.StartIndex * indexSize;
		int indexCount = (int)section.PrimitiveCount * 3;
		d.Indices = new int[indexCount];
		for ( int i = 0; i < indexCount; i++ )
		{
			int p = indexStart + i * indexSize;
			if ( p + indexSize > buffer.Length ) break;
			d.Indices[i] = indexSize == 2 ? BitConverter.ToUInt16( buffer, p ) : (int)BitConverter.ToUInt32( buffer, p );
		}

		return d;
	}

	// Only the triangles of the parts keep takes, by each triangle's first vertex; a mesh without parts is all part 0.
	public static DecodedSection KeepParts( DecodedSection d, Func<int, bool> keep )
	{
		int Part( int vertex ) => d.Parts is null ? 0 : d.Parts[vertex];
		var remap = new int[d.Positions.Length];
		Array.Fill( remap, -1 );
		var used = new List<int>();
		var indices = new List<int>( d.Indices.Length );
		for ( int t = 0; t + 2 < d.Indices.Length; t += 3 )
		{
			if ( !keep( Part( d.Indices[t] ) ) ) continue;
			for ( int k = 0; k < 3; k++ )
			{
				int v = d.Indices[t + k];
				if ( remap[v] < 0 ) { remap[v] = used.Count; used.Add( v ); }
				indices.Add( remap[v] );
			}
		}
		if ( indices.Count == 0 ) return null;

		T[] Take<T>( T[] a, int per = 1 )
		{
			if ( a is null ) return null;
			var r = new T[used.Count * per];
			for ( int i = 0; i < used.Count; i++ )
				Array.Copy( a, used[i] * per, r, i * per, per );
			return r;
		}
		return new DecodedSection
		{
			MaterialName = d.MaterialName,
			Positions = Take( d.Positions ),
			Normals = Take( d.Normals ),
			Tangents = Take( d.Tangents ),
			TexCoords0 = Take( d.TexCoords0 ),
			TexCoords1 = Take( d.TexCoords1 ),
			LightmapUvs = Take( d.LightmapUvs ),
			Colors = Take( d.Colors ),
			BoneIndices = Take( d.BoneIndices, 4 ),
			BoneWeights = Take( d.BoneWeights, 4 ),
			Parts = Take( d.Parts ),
			Indices = indices.ToArray(),
		};
	}

	static void ApplyPartTransforms(DecodedSection d, BoneTransform[] parts, int count )
	{
		for ( int i = 0; i < count; i++ )
		{
			int part = d.BoneIndices[i * 8];
			if ( (uint)part >= (uint)parts.Length ) continue;
			var t = parts[part];

			var p = d.Positions[i];
			d.Positions[i] = p.x * t.Right + p.y * t.Up + p.z * t.Forward + t.Translation;

			if ( d.Normals != null )
			{
				var n = d.Normals[i];
				d.Normals[i] = (n.x * t.Right + n.y * t.Up + n.z * t.Forward).Normal;
			}
			if ( d.Tangents != null )
			{
				var tg = d.Tangents[i];
				var v = (tg.x * t.Right + tg.y * t.Up + tg.z * t.Forward).Normal;
				d.Tangents[i] = new Vector4( v, tg.w );
			}
		}
	}

	// Keeps the four most significant influences per vertex.
	static void ReduceBones( DecodedSection d, int count )
	{
		if ( d.BoneIndices == null ) return;

		// Indices with flag 0x8000 are procedural bones, not part of the skeleton asset: the consumer decides what to attach them to.

		var outIdx = new ushort[count * 4];
		var outW = new byte[count * 4];
		var w = d.BoneWeights;

		var order = new int[8];
		for ( int i = 0; i < count; i++ )
		{
			for ( int k = 0; k < 8; k++ ) order[k] = k;
			for ( int a = 0; a < 4; a++ )
			{
				int best = a;
				for ( int b = a + 1; b < 8; b++ )
					if ( W( w, i, order[b] ) > W( w, i, order[best] ) ) best = b;
				(order[a], order[best]) = (order[best], order[a]);
			}

			int sum = 0;
			for ( int k = 0; k < 4; k++ ) sum += W( w, i, order[k] );
			if ( w == null ) { outW[i * 4] = 255; outIdx[i * 4] = d.BoneIndices[i * 8]; continue; }

			int total = 0;
			for ( int k = 0; k < 4; k++ )
			{
				int src = order[k];
				outIdx[i * 4 + k] = d.BoneIndices[i * 8 + src];
				int nw = sum > 0 ? W( w, i, src ) * 255 / sum : (k == 0 ? 255 : 0);
				outW[i * 4 + k] = (byte)nw;
				total += nw;
			}
			outW[i * 4] = (byte)(outW[i * 4] + (255 - total)); // keep sum at 255
		}

		d.BoneIndices = outIdx;
		d.BoneWeights = outW;
	}

	static int W( byte[] w, int vertex, int slot ) => w == null ? (slot == 0 ? 255 : 0) : w[vertex * 8 + slot];

	static uint PackColor( Vector4 v )
	{
		static uint C( float f ) => (uint)Math.Clamp( (int)(f * 255f + 0.5f), 0, 255 );
		return C( v.x ) | (C( v.y ) << 8) | (C( v.z ) << 16) | (C( v.w ) << 24);
	}

	static float H( byte[] b, int p ) => DataReader.HalfToFloat( BitConverter.ToUInt16( b, p ) );

	// Half positions reach past 65504, for backdrops: the exponent that means infinity or NaN elsewhere is one more power of two.
	static Vector3 ReadPosition( byte[] b, int p, byte format )
	{
		if ( format is Half3 or Half4 ) return new Vector3( FarHalf( b, p ), FarHalf( b, p + 2 ), FarHalf( b, p + 4 ) );
		var v = ReadFloat4( b, p, format );
		return new Vector3( v.x, v.y, v.z );
	}

	static float FarHalf( byte[] b, int p )
	{
		const int Exponent = 0x7C00;
		int h = BitConverter.ToUInt16( b, p );
		if ( (h & Exponent) != Exponent ) return H( b, p );
		float value = 65536f + (h & 0x3FF) * 64f;
		return (h & 0x8000) != 0 ? -value : value;
	}

	// How many components an element of a format has.
	static int Components( byte format ) => format switch
	{
		>= Float and <= Float4 => format - Float + 1,
		>= Half and <= Half4 => format - Half + 1,
		Short2N or UShort2 or UShort2N => 2,
		>= Byte4 and <= UByte4N or Short4N or UShort4 or UShort4N => 4,
		_ => 0,
	};

	static float Component( byte[] b, int p, byte format ) => format switch
	{
		<= Float4 => BitConverter.ToSingle( b, p ),
		<= Half4 => H( b, p ),
		Byte4 => (sbyte)b[p],
		Byte4N => (sbyte)b[p] / 127f,
		UByte4 => b[p],
		UByte4N => b[p] / 255f,
		Short2N or Short4N => BitConverter.ToInt16( b, p ) / 32767f,
		UShort2 or UShort4 => BitConverter.ToUInt16( b, p ),
		_ => BitConverter.ToUInt16( b, p ) / 65535f,
	};

	/// <summary>An element's components, those it doesn't have zero.</summary>
	public static Vector4 ReadFloat4( byte[] b, int p, byte format )
	{
		int count = Components( format ), size = ComponentSize( format );
		var v = Vector4.Zero;
		if ( count > 0 ) v.x = Component( b, p, format );
		if ( count > 1 ) v.y = Component( b, p + size, format );
		if ( count > 2 ) v.z = Component( b, p + size * 2, format );
		if ( count > 3 ) v.w = Component( b, p + size * 3, format );
		return v;
	}

	// Every component of a unit vector or quaternion but the largest is within this of zero.
	const float SmallRange = 0.70710678f;

	static float Small( float fraction ) => (fraction * 2 - 1) * SmallRange;

	static float Largest( float sumOfOthersSquared ) => MathF.Sqrt( MathF.Max( 0, 1 - sumOfOthersSquared ) );

	/// <summary>
	/// A vertex's frame packed as a rotation: its quaternion without the largest component. From the top, 10, 9 and 10 bits of
	/// the others in the order x, y, z, w; 2 of which is left out; 1 set where the binormal isn't mirrored.
	/// </summary>
	public static void UnpackQuaternion( uint packed, out Vector3 tangent, out Vector3 binormal, out Vector3 normal )
	{
		float a = Small( (packed >> 22) / 1023f ), b = Small( (packed >> 13 & 511) / 511f ), c = Small( (packed >> 3 & 1023) / 1023f );
		float left = Largest( a * a + b * b + c * c );
		var (x, y, z, w) = (packed >> 1 & 3) switch
		{
			0 => (left, a, b, c),
			1 => (a, left, b, c),
			2 => (a, b, left, c),
			_ => (a, b, c, left),
		};

		// The normal is the rotated x axis, the tangent the rotated y axis turned back.
		normal = new Vector3( 1 - 2 * (y * y + z * z), 2 * (x * y + w * z), 2 * (x * z - w * y) ).Normal;
		tangent = -new Vector3( 2 * (x * y - w * z), 1 - 2 * (x * x + z * z), 2 * (y * z + w * x) ).Normal;
		binormal = Vector3.Cross( tangent, normal );
		if ( (packed & 1) == 0 ) binormal = -binormal;
	}

	/// <summary>
	/// A vertex's frame packed as its normal and the turn of its tangent round it. Three components, from 0 to 1, are the normal's
	/// two smaller ones and the turn. The fourth is a byte of bits: 0, the largest component is negative; 1 and 2, which axis
	/// that is; 3, the binormal is mirrored; 4 and 5, one more bit on top of each smaller component; 6 and 7, two on the turn.
	/// </summary>
	public static void UnpackAxisAngle( Vector4 packed, out Vector3 tangent, out Vector3 binormal, out Vector3 normal )
	{
		// A quarter over, so that rounding can't take a bit off.
		int bits = (int)(packed.w * 255 + 0.25f);
		bool Bit( int index ) => (bits >> index & 1) != 0;

		float a = Small( (packed.x + (bits >> 4 & 1)) / 2 ), b = Small( (packed.y + (bits >> 5 & 1)) / 2 );
		float turn = (packed.z + (bits >> 6 & 3)) * MathF.PI / 2;
		float largest = Largest( a * a + b * b );
		if ( Bit( 0 ) ) largest = -largest;

		normal = (Bit( 1 ), Bit( 2 )) switch
		{
			(true, true) => new Vector3( largest, a, b ),
			(true, false) => new Vector3( a, largest, b ),
			(false, true) => new Vector3( a, b, largest ),
			(false, false) => new Vector3( largest, b, a ),
		};
		normal = normal.Normal;

		// The turn is from an axis square to the normal, z crossed with it where bit 1 is set, else y.
		var start = Vector3.Cross( Bit( 1 ) ? new Vector3( 0, 0, 1 ) : new Vector3( 0, 1, 0 ), normal ).Normal;
		var turned = start * MathF.Cos( turn ) + Vector3.Cross( normal, start ) * MathF.Sin( turn );

		tangent = -turned;
		binormal = Vector3.Cross( normal, turned );
		if ( Bit( 3 ) ) binormal = -binormal;
	}
}
