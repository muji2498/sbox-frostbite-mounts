using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Frostbite.Ant;

/// <summary>
/// A GenericData asset bank, the container ANT animation data is streamed in. Its second version (GD.REF2 and GD.DAT2
/// sections, as later games stream) has the same layouts with 12 byte section headers, pointers relative to where
/// they're stored and 64-bit keys for references; a key reads as a guid of its 8 bytes.
/// </summary>
public sealed class AntBank
{
	public const uint ResType = 0x51A3C853;

	public List<AntObject> Objects { get; } = new();
	public Dictionary<ulong, AntType> TypesByHash { get; } = new();
	public Dictionary<Guid, AntObject> ByGuid { get; } = new();

	readonly byte[] _data;

	// Packaging 3 banks: full guids of objects in other banks to this bank's short ids.
	public Dictionary<Guid, Guid> GuidMap { get; } = new();

	public uint Packaging { get; }

	// GD.REF2 and GD.DAT2 sections.
	bool _v2;

	public AntBank( byte[] data )
	{
		_data = data;
		Packaging = BinaryPrimitives.ReadUInt32BigEndian( data );
		int sections = IsTag( 4, "GD." ) || data.Length < 8 ? 4 : 4 + (int)BinaryPrimitives.ReadUInt32BigEndian( data.AsSpan( 4 ) );
		_v2 = IsTag( sections, "GD.REF2" ) || IsTag( sections + 16, "GD.REF2" ) || IsTag( sections, "GD.DAT2" );
		if ( Packaging == 3 && data.Length > 60 && !_v2 )
		{
			uint mapBytes = BinaryPrimitives.ReadUInt32BigEndian( data.AsSpan( 56 ) );
			int count = (int)Math.Min( mapBytes / 20, (uint)((data.Length - 60) / 20) );
			for ( int i = 0; i < count; i++ )
			{
				int p = 60 + i * 20;
				// The map is little-endian, unlike the sections.
				var full = new Guid( data.AsSpan( p, 16 ) );
				var shortId = new Guid( BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( p + 16 ) ), 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 );
				GuidMap.TryAdd( full, shortId );
			}
		}

		ReadSections( sections, data.Length );

		foreach ( var o in Objects )
			if ( o.Guid != Guid.Empty ) ByGuid.TryAdd( o.Guid, o );
	}

	bool IsTag( int pos, string tag )
	{
		if ( pos + tag.Length > _data.Length ) return false;
		for ( int i = 0; i < tag.Length; i++ ) if ( _data[pos + i] != tag[i] ) return false;
		return true;
	}

	void ReadSections( int pos, int end )
	{
		var deferred = new List<(int Start, bool Big)>();
		while ( pos + 16 <= end && IsTag( pos, "GD." ) )
		{
			var tag = Encoding.ASCII.GetString( _data, pos, 7 );
			bool big = _data[pos + 7] == 'b';
			uint size = U32( pos + 8, big );

			switch ( tag )
			{
				case "GD.STRM":
					// A wrapper: its sections follow a 16 byte header.
					ReadSections( pos + 16, (int)Math.Min( end, pos + size ) );
					return;
				case "GD.REFL":
					ReadReflection( pos + 16, big );
					break;
				case "GD.DATA":
					deferred.Add( (pos + 16, big) );
					break;
				case "GD.REF2":
					ReadReflection( pos + 12, big );
					break;
				case "GD.DAT2":
					deferred.Add( (pos + 12, big) );
					break;
			}

			if ( size < 16 ) break;
			pos += (int)size;
		}

		// Data needs every type, and the reflection section may come after it.
		foreach ( var (start, big) in deferred )
		{
			try { Objects.Add( ReadDataRoot( start, big, 0 ) ); }
			catch ( Exception ) { }
		}
	}

	readonly Dictionary<int, AntType> _typesByOffset = new();

	void ReadReflection( int dataOffset, bool big )
	{
		long count = I64( dataOffset, big );
		for ( int i = 0; i < count; i++ )
		{
			GetType( dataOffset, Target( dataOffset + 8 + i * 8, dataOffset, big ), big );
		}
	}

	AntType GetType( int dataOffset, int pos, bool big )
	{
		if ( _typesByOffset.TryGetValue( pos, out var existing ) ) return existing;

		int minSlot = I32( pos, big ), maxSlot = I32( pos + 4, big );
		int fieldCount = Math.Max( 0, maxSlot - minSlot + 1 );
		var type = new AntType
		{
			Size = U32( pos + 8, big ),
			Alignment = U32( pos + 12, big ),
			Native = _data[pos + 25] != 0,
			Hash = U32( pos + 28, big ),
		};
		uint stringTable = U32( pos + 16, big );
		_typesByOffset[pos] = type;

		int entries = pos + 32;
		type.Name = CString( entries + fieldCount * 32 + 1 );

		for ( int f = 0; f < fieldCount; f++ )
		{
			int e = entries + f * 32;
			uint elemSize = U32( e + 4, big );
			ushort fieldCountValue = U16( e + 16, big );
			if ( elemSize == 0 || fieldCountValue == 0 ) continue;

			var field = new AntField
			{
				ElementSize = elemSize,
				Offset = U32( e + 8, big ),
				Name = CString( pos + (int)stringTable + (int)U32( e + 12, big ) ),
				Flags = U16( e + 18, big ),
				ElementAlign = U16( e + 20, big ),
			};
			field.Type = GetType( dataOffset, Target( e + 24, dataOffset, big ), big );
			type.Fields.Add( field );
		}

		TypesByHash.TryAdd( type.Hash, type );
		return type;
	}

	AntObject ReadDataRoot( int dataOffset, bool big, int depth, int section = -1 )
	{
		int relBase = section >= 0 ? section : dataOffset;
		ulong typeHash = U64( dataOffset + 16, big );
		ushort offset = U16( dataOffset + 28, big );
		if ( !TypesByHash.TryGetValue( (uint)typeHash, out var type ) && !TypesByHash.TryGetValue( (uint)(typeHash >> 32), out type ) )
			throw new InvalidDataException( $"unknown type {typeHash:X16}" );

		var obj = ReadStruct( type, relBase, dataOffset + offset, big, 0 );
		obj.DataOffset = dataOffset;
		obj.SectionOffset = relBase;
		obj.BigEndian = big;

		// A base class lives in its own header further on.
		int baseFrom = _v2 ? relBase : dataOffset;
		if ( depth < 8 && obj.Fields.TryGetValue( "__base", out var b ) && b is long baseRel && baseRel > 0 && baseFrom + baseRel + 32 <= _data.Length )
		{
			var baseObj = ReadDataRoot( baseFrom + (int)baseRel, big, depth + 1 );
			foreach ( var kv in baseObj.Fields ) obj.Fields.TryAdd( kv.Key, kv.Value );
			obj.BaseType = baseObj.Type;
		}

		return obj;
	}

	AntObject ReadStruct( AntType type, int dataOffset, int pos, bool big, int depth )
	{
		var obj = new AntObject { Type = type.Name };
		foreach ( var field in type.Fields )
		{
			try { obj.Fields[field.Name] = ReadField( field, dataOffset, pos + (int)field.Offset, big, depth ); }
			catch ( Exception ) { }
		}
		if ( obj["__key"] is Guid key ) obj.Fields.TryAdd( "__guid", key );
		return obj;
	}

	public List<(int Offset, AntObject Object)> ScanAfter( AntObject owner, int length )
	{
		var found = new List<(int, AntObject)>();
		for ( int rel = 8; rel < length && owner.DataOffset + rel + 32 <= _data.Length; rel += 8 )
		{
			ulong hash = U64( owner.DataOffset + rel + 16, owner.BigEndian );
			if ( !TypesByHash.ContainsKey( (uint)hash ) && !TypesByHash.ContainsKey( (uint)(hash >> 32) ) ) continue;
			try { found.Add( (rel, ReadDataRoot( owner.DataOffset + rel, owner.BigEndian, 0 )) ); } catch ( Exception ) { }
		}
		return found;
	}

	// The objects a DataRef field points at: embedded further on, at an offset from the owner's header.
	public List<AntObject> Embedded( AntObject owner, string field )
	{
		var result = new List<AntObject>();
		void Add( object v )
		{
			switch ( v )
			{
				case long rel when rel != 0 && owner.SectionOffset + rel >= 0 && owner.SectionOffset + rel + 32 <= _data.Length:
					try
					{
						result.Add( ReadDataRoot( owner.SectionOffset + (int)rel, owner.BigEndian, 0, owner.SectionOffset ) );
					}
					catch ( Exception ) { }
					break;
				case object[] list:
					foreach ( var x in list ) Add( x );
					break;
			}
		}
		Add( owner[field] );
		return result;
	}

	object ReadField( AntField field, int dataOffset, int pos, bool big, int depth )
	{
		bool array = (field.Flags & 1) != 0 || field.Type.Name == "String";
		if ( !array ) return ReadValue( field.Type, dataOffset, pos, big, depth );

		uint count = U32( pos + 4, big );
		int start = Target( pos + 8, dataOffset, big );
		if ( count == 0 || start < 0 || start >= _data.Length ) return field.Type.Name == "String" ? "" : Array.Empty<object>();

		if ( field.Type.Name == "String" ) return Encoding.UTF8.GetString( _data, start, (int)count ).TrimEnd( '\0' );

		switch ( field.Type.Name )
		{
			case "UInt8": return _data.AsSpan( start, (int)count ).ToArray();
			case "UInt16": { var a = new ushort[count]; for ( int i = 0; i < count; i++ ) a[i] = U16( start + i * 2, big ); return a; }
			case "Int16": { var a = new short[count]; for ( int i = 0; i < count; i++ ) a[i] = (short)U16( start + i * 2, big ); return a; }
			case "UInt32": { var a = new uint[count]; for ( int i = 0; i < count; i++ ) a[i] = U32( start + i * 4, big ); return a; }
			case "Int32": { var a = new int[count]; for ( int i = 0; i < count; i++ ) a[i] = I32( start + i * 4, big ); return a; }
			case "Float": { var a = new float[count]; for ( int i = 0; i < count; i++ ) a[i] = BitConverter.Int32BitsToSingle( I32( start + i * 4, big ) ); return a; }
		}

		int stride = (int)Align( field.Type.Name == "Guid" ? 16 : field.Type.Name == "DataRef" ? 8 : (int)field.Type.Size, Math.Max( 1, (int)field.ElementAlign ) );
		var list = new object[count];
		for ( int i = 0; i < count; i++ ) list[i] = ReadValue( field.Type, dataOffset, start + i * stride, big, depth );
		return list;
	}

	object ReadValue( AntType type, int dataOffset, int pos, bool big, int depth )
	{
		switch ( type.Name )
		{
			case "Bool": return _data[pos] != 0;
			case "Int8": return (sbyte)_data[pos];
			case "UInt8": return _data[pos];
			case "Int16": return (short)U16( pos, big );
			case "UInt16": return U16( pos, big );
			case "Int32": return I32( pos, big );
			case "UInt32": return U32( pos, big );
			case "Int64": return I64( pos, big );
			case "UInt64": return U64( pos, big );
			case "Float": return BitConverter.Int32BitsToSingle( I32( pos, big ) );
			case "Double": return BitConverter.Int64BitsToDouble( I64( pos, big ) );
			case "Guid": return big ? BigGuid( _data, pos ) : new Guid( _data.AsSpan( pos, 16 ) );
			case "DataRef": return _v2 ? (U64( pos, big ) == 0 ? 0L : (long)(Target( pos, dataOffset, big ) - dataOffset)) : I64( pos, big );
			case "Key" when _v2: return new Guid( _data.AsSpan( pos, 8 ).ToArray().Concat( new byte[8] ).ToArray() );
		}
		if ( depth > 16 || type.Fields.Count == 0 ) return null;
		return ReadStruct( type, dataOffset, pos, big, depth + 1 );
	}

	// Data1, Data2 and Data3 are big-endian; the last 8 bytes are as stored.
	static Guid BigGuid( byte[] d, int p ) => new(
		BinaryPrimitives.ReadUInt32BigEndian( d.AsSpan( p ) ), BinaryPrimitives.ReadUInt16BigEndian( d.AsSpan( p + 4 ) ), BinaryPrimitives.ReadUInt16BigEndian( d.AsSpan( p + 6 ) ),
		d[p + 8], d[p + 9], d[p + 10], d[p + 11], d[p + 12], d[p + 13], d[p + 14], d[p + 15] );

	static long Align( long v, long a ) => (v + a - 1) / a * a;

	// Where a pointer stored at pos leads: from the section in the first version, from itself in the second, whose top
	// four bits are flags.
	int Target( int pos, int section, bool big )
	{
		if ( !_v2 ) return section + (int)I64( pos, big );
		long v = (long)(U64( pos, big ) << 4) >> 4;
		return pos + (int)v;
	}

	string CString( int pos )
	{
		int end = pos;
		while ( end < _data.Length && _data[end] != 0 ) end++;
		return Encoding.ASCII.GetString( _data, pos, end - pos );
	}

	ushort U16( int p, bool big ) => big ? BinaryPrimitives.ReadUInt16BigEndian( _data.AsSpan( p ) ) : BinaryPrimitives.ReadUInt16LittleEndian( _data.AsSpan( p ) );
	uint U32( int p, bool big ) => big ? BinaryPrimitives.ReadUInt32BigEndian( _data.AsSpan( p ) ) : BinaryPrimitives.ReadUInt32LittleEndian( _data.AsSpan( p ) );
	int I32( int p, bool big ) => (int)U32( p, big );
	ulong U64( int p, bool big ) => big ? BinaryPrimitives.ReadUInt64BigEndian( _data.AsSpan( p ) ) : BinaryPrimitives.ReadUInt64LittleEndian( _data.AsSpan( p ) );
	long I64( int p, bool big ) => (long)U64( p, big );
}

public sealed class AntType
{
	public string Name;
	public uint Hash, Size, Alignment;
	public bool Native;
	public List<AntField> Fields { get; } = new();
	public override string ToString() => Name;
}

public sealed class AntField
{
	public string Name;
	public AntType Type;
	public uint Offset, ElementSize;
	public ushort Flags, ElementAlign;
}

public sealed class AntObject
{
	public string Type;
	public string BaseType;
	public Dictionary<string, object> Fields { get; } = new( StringComparer.Ordinal );

	public object this[string field] => Fields.TryGetValue( field, out var v ) ? v : null;
	public string Name => this["__name"] as string ?? this["Name"] as string;
	public Guid Guid => this["__guid"] is Guid g ? g : Guid.Empty;
	public int DataOffset;
	// Every DataRef inside the top-level object, nested ones too, is an offset from here.
	public int SectionOffset;
	public bool BigEndian;

	public T Get<T>( string field, T fallback = default )
	{
		var v = this[field];
		if ( v is T t ) return t;
		try { return v is null || v is Array ? fallback : (T)Convert.ChangeType( v, typeof( T ) ); }
		catch { return fallback; }
	}

	public override string ToString() => $"{Type} {Name}";
}
