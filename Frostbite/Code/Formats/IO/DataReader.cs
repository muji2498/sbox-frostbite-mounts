using System;
using System.Text;

namespace Frostbite.IO;

/// <summary>
/// Little and big endian reader over a byte array.
/// </summary>
public sealed class DataReader
{
	public byte[] Buffer { get; }
	public int Position;
	public int Start { get; }
	public int End { get; }

	public DataReader( byte[] buffer ) : this( buffer, 0, buffer.Length ) { }

	public DataReader( byte[] buffer, int start, int length )
	{
		Buffer = buffer;
		Start = start;
		Position = start;
		End = start + length;
	}

	public int Length => End - Start;
	public int Remaining => End - Position;
	public bool Eof => Position >= End;

	public int Offset
	{
		get => Position - Start;
		set => Position = Start + value;
	}

	public byte ReadByte() => Buffer[Position++];
	public sbyte ReadSByte() => (sbyte)Buffer[Position++];
	public bool ReadBool() => Buffer[Position++] != 0;

	public short ReadInt16() { var v = BitConverter.ToInt16( Buffer, Position ); Position += 2; return v; }
	public ushort ReadUInt16() { var v = BitConverter.ToUInt16( Buffer, Position ); Position += 2; return v; }
	public int ReadInt32() { var v = BitConverter.ToInt32( Buffer, Position ); Position += 4; return v; }
	public uint ReadUInt32() { var v = BitConverter.ToUInt32( Buffer, Position ); Position += 4; return v; }
	public long ReadInt64() { var v = BitConverter.ToInt64( Buffer, Position ); Position += 8; return v; }
	public ulong ReadUInt64() { var v = BitConverter.ToUInt64( Buffer, Position ); Position += 8; return v; }
	public float ReadSingle() { var v = BitConverter.ToSingle( Buffer, Position ); Position += 4; return v; }
	public double ReadDouble() { var v = BitConverter.ToDouble( Buffer, Position ); Position += 8; return v; }

	public float ReadHalf()
	{
		ushort h = ReadUInt16();
		return HalfToFloat( h );
	}

	public static float HalfToFloat( ushort h ) => (float)BitConverter.UInt16BitsToHalf( h );

	public ushort ReadUInt16BE() { var v = (ushort)((Buffer[Position] << 8) | Buffer[Position + 1]); Position += 2; return v; }
	public uint ReadUInt32BE()
	{
		var v = (uint)((Buffer[Position] << 24) | (Buffer[Position + 1] << 16) | (Buffer[Position + 2] << 8) | Buffer[Position + 3]);
		Position += 4;
		return v;
	}
	public int ReadInt32BE() => (int)ReadUInt32BE();
	public ulong ReadUInt64BE() => ((ulong)ReadUInt32BE() << 32) | ReadUInt32BE();
	public long ReadInt64BE() => (long)ReadUInt64BE();

	public Guid ReadGuid()
	{
		var g = new Guid( Buffer.AsSpan( Position, 16 ) );
		Position += 16;
		return g;
	}

	// Big-endian guid, as stored in binary superbundles.
	public Guid ReadGuidBE()
	{
		var b = ReadBytes( 16 );
		// Data1, Data2 and Data3 are byte-swapped.
		(b[0], b[3]) = (b[3], b[0]); (b[1], b[2]) = (b[2], b[1]);
		(b[4], b[5]) = (b[5], b[4]);
		(b[6], b[7]) = (b[7], b[6]);
		return new Guid( b );
	}

	public Sha1 ReadSha1()
	{
		var s = new Sha1( Buffer, Position );
		Position += 20;
		return s;
	}

	public byte[] ReadBytes( int count )
	{
		var b = new byte[count];
		System.Buffer.BlockCopy( Buffer, Position, b, 0, count );
		Position += count;
		return b;
	}

	public string ReadNullTerminatedString()
	{
		int start = Position;
		while ( Position < End && Buffer[Position] != 0 ) Position++;
		var s = Encoding.UTF8.GetString( Buffer, start, Position - start );
		if ( Position < End ) Position++;
		return s;
	}

	public string ReadSizedString( int length )
	{
		var s = Encoding.UTF8.GetString( Buffer, Position, length );
		Position += length;
		int nul = s.IndexOf( '\0' );
		return nul >= 0 ? s[..nul] : s;
	}

	public int Read7BitEncodedInt() => (int)Read7BitEncodedLong();

	public long Read7BitEncodedLong()
	{
		long result = 0;
		int shift = 0;
		while ( true )
		{
			byte b = ReadByte();
			result |= (long)(b & 0x7F) << shift;
			if ( (b & 0x80) == 0 ) return result;
			shift += 7;
		}
	}

	public void Align( int alignment )
	{
		int off = Offset;
		int rem = off % alignment;
		if ( rem != 0 ) Offset = off + (alignment - rem);
	}
}

public readonly struct Sha1 : IEquatable<Sha1>
{
	readonly ulong _a, _b;
	readonly uint _c;

	public Sha1( byte[] buffer, int offset )
	{
		_a = BitConverter.ToUInt64( buffer, offset );
		_b = BitConverter.ToUInt64( buffer, offset + 8 );
		_c = BitConverter.ToUInt32( buffer, offset + 16 );
	}

	public void Write( System.IO.BinaryWriter to ) { to.Write( _a ); to.Write( _b ); to.Write( _c ); }

	public bool IsZero => _a == 0 && _b == 0 && _c == 0;

	public bool Equals( Sha1 other ) => _a == other._a && _b == other._b && _c == other._c;
	public override bool Equals( object obj ) => obj is Sha1 s && Equals( s );
	public override int GetHashCode() => HashCode.Combine( _a, _b, _c );
	public static bool operator ==( Sha1 a, Sha1 b ) => a.Equals( b );
	public static bool operator !=( Sha1 a, Sha1 b ) => !a.Equals( b );

	public override string ToString()
	{
		var sb = new StringBuilder( 40 );
		foreach ( var v in new[] { _a, _b } )
			for ( int i = 0; i < 8; i++ ) sb.Append( ((byte)(v >> (8 * i))).ToString( "x2" ) );
		for ( int i = 0; i < 4; i++ ) sb.Append( ((byte)(_c >> (8 * i))).ToString( "x2" ) );
		return sb.ToString();
	}
}
