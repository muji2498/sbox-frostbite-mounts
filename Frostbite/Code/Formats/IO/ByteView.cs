using System;
using System.Buffers.Binary;
using System.Text;

namespace Frostbite.IO;

/// <summary>
/// Reads values at given places in a byte array. Little endian, but for the methods that say otherwise.
/// </summary>
public readonly struct ByteView( byte[] data )
{
	public byte[] Data { get; } = data;
	public int Length => Data.Length;

	ReadOnlySpan<byte> From( long at ) => Data.AsSpan( checked((int)at) );

	public byte U8( long at ) => Data[at];
	public ushort U16( long at ) => BinaryPrimitives.ReadUInt16LittleEndian( From( at ) );
	public int I32( long at ) => BinaryPrimitives.ReadInt32LittleEndian( From( at ) );
	public uint U32( long at ) => BinaryPrimitives.ReadUInt32LittleEndian( From( at ) );
	public long I64( long at ) => BinaryPrimitives.ReadInt64LittleEndian( From( at ) );
	public ulong U64( long at ) => BinaryPrimitives.ReadUInt64LittleEndian( From( at ) );
	public float F32( long at ) => BinaryPrimitives.ReadSingleLittleEndian( From( at ) );
	public double F64( long at ) => BinaryPrimitives.ReadDoubleLittleEndian( From( at ) );
	public Guid Guid( long at ) => new( From( at )[..16] );
	public Sha1 Sha1( long at ) => new( Data, checked((int)at) );

	public uint BigU32( long at ) => BinaryPrimitives.ReadUInt32BigEndian( From( at ) );
	public ulong BigU64( long at ) => BinaryPrimitives.ReadUInt64BigEndian( From( at ) );
	public Guid BigGuid( long at ) => new( From( at )[..16], bigEndian: true );

	public byte[] Bytes( long at, int count ) => From( at )[..count].ToArray();

	/// <summary>Text up to its terminating zero, or the end of the data.</summary>
	public string Text( long at ) => UntilZero( From( at ) );

	/// <summary>Text in a field of a fixed size, padded with zeros.</summary>
	public string Text( long at, int size ) => UntilZero( From( at )[..size] );

	static string UntilZero( ReadOnlySpan<byte> bytes )
	{
		int end = bytes.IndexOf( (byte)0 );
		return Encoding.UTF8.GetString( end < 0 ? bytes : bytes[..end] );
	}

	/// <summary>A run of values, the size of each apart.</summary>
	public T[] Array<T>( long at, int count, int size, Func<ByteView, long, T> read )
	{
		var values = new T[count];
		for ( int i = 0; i < count; i++ ) values[i] = read( this, at + (long)i * size );
		return values;
	}
}
