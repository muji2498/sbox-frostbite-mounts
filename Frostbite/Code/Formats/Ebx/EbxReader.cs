using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Frostbite.IO;

namespace Frostbite.Ebx;

/// <summary>What a field holds: 5 bits of its type.</summary>
public enum EbxFieldType : byte
{
	Inherited = 0,
	Struct = 2,
	Pointer = 3,
	Array = 4,
	String = 6,
	CString = 7,
	Enum = 8,
	FileRef = 9,
	Boolean = 10,
	Int8 = 11,
	UInt8 = 12,
	Int16 = 13,
	UInt16 = 14,
	Int32 = 15,
	UInt32 = 16,
	UInt64 = 17,
	Int64 = 18,
	Float32 = 19,
	Float64 = 20,
	Guid = 21,
	Sha1 = 22,
	ResourceRef = 23,
	TypeRef = 25,
	BoxedValueRef = 26,
}

/// <summary>A field of a type: its flags, the type it refers to, and where in an object it is.</summary>
public readonly record struct EbxFieldDesc( string Name, ushort Type, ushort ClassRef, uint DataOffset )
{
	public EbxFieldType FieldType => (EbxFieldType)(Type >> 4 & 31);
}

/// <summary>A type: its flags, which fields are its own, and its instances' size and alignment.</summary>
public readonly record struct EbxClassDesc( string Name, ushort Type, int FieldIndex, byte FieldCount, byte Alignment, ushort Size )
{
	public EbxFieldType FieldType => (EbxFieldType)(Type >> 4 & 31);
}

public readonly record struct EbxImport( Guid FileGuid, Guid ClassGuid );

public sealed class EbxPointer
{
	public static readonly EbxPointer Null = new();

	public EbxObject Internal { get; init; }
	public EbxImport? External { get; init; }

	public bool IsNull => Internal == null && External == null;
	public override string ToString() => Internal != null ? $"-> {Internal.Type}" : External != null ? $"-> ext {External.Value.FileGuid}/{External.Value.ClassGuid}" : "null";
}

public sealed class EbxObject
{
	public string Type { get; init; }
	public Guid InstanceGuid { get; set; }
	public Dictionary<string, object> Fields { get; } = new( StringComparer.OrdinalIgnoreCase );

	public object this[string field] => Fields.TryGetValue( field, out var v ) ? v : null;

	public T Get<T>( string field, T fallback = default ) => this[field] is T t ? t : fallback;

	public List<object> GetArray( string field ) => this[field] as List<object> ?? new List<object>();

	public EbxObject GetObject( string field ) => this[field] switch
	{
		EbxObject o => o,
		EbxPointer p => p.Internal,
		_ => null
	};

	public override string ToString() => Type;

	public static EbxObject From( object value ) => value switch
	{
		EbxObject o => o,
		EbxPointer { Internal: { } i } => i,
		_ => null,
	};
}

public sealed class EbxPartition
{
	public Guid FileGuid { get; init; }
	public List<EbxObject> Objects { get; init; }
	public List<EbxImport> Imports { get; init; }
	public EbxObject Root => Objects.Count > 0 ? Objects[0] : null;
}

/// <summary>
/// Reads EBX partitions that describe their own types.
/// </summary>
/// <remarks>
/// A 64 byte header; imports; the names of types and fields; fields; types; how many instances there are of each type in turn;
/// and, on the next 16 bytes, arrays. Text follows, then the instances one after another, then what the arrays hold.
/// </remarks>
public sealed class EbxReader
{
	const uint Version2 = 0x0FB2D1CE, Version4 = 0x0FB4D1CE;

	const int HeaderSize = 64, ImportSize = 32, FieldSize = 16, ClassSize = 16, InstanceSize = 4, ArraySize = 12;
	const int FileGuidAt = 40, GuidSize = 16;

	const uint NoText = uint.MaxValue;
	// The top bit of a pointer: it's to an import, not one of the partition's own objects.
	const uint ToImport = 0x80000000;

	readonly record struct ArrayDesc( uint Offset, int Count, int ClassRef );

	readonly ByteView _file;
	readonly int _text, _instanceData, _arrayData;
	// How many of the groups of instances, from the first, are of objects other partitions can refer to. Each starts with its guid.
	readonly int _exportedGroups;
	readonly EbxFieldDesc[] _fields;
	readonly EbxClassDesc[] _classes;
	readonly (ushort ClassRef, ushort Count)[] _instances;
	readonly ArrayDesc[] _arrays;

	EbxObject[] _objects;

	public static Action<string> Trace;

	public Guid FileGuid { get; }
	public List<EbxImport> Imports { get; }
	public IReadOnlyList<EbxClassDesc> Classes => _classes;
	public IReadOnlyList<EbxFieldDesc> FieldDescs => _fields;
	public IReadOnlyList<(ushort ClassRef, ushort Count)> Instances => _instances;
	public string RootType => _instances.Length > 0 ? _classes[_instances[0].ClassRef].Name : null;
	public string DebugInfo => $"length {_file.Length} text {_text} instances {_instanceData} arrays {_arrayData} exported groups {_exportedGroups}: {string.Join( " ", _arrays )}";

	public static bool IsEbx( byte[] data ) => data.Length >= 4 && new ByteView( data ).U32( 0 ) is Version2 or Version4;

	public EbxReader( byte[] data )
	{
		if ( !IsEbx( data ) ) throw new InvalidDataException( "Not an EBX file" );
		var file = _file = new ByteView( data );

		int imports = file.I32( 12 ), instances = file.U16( 16 );
		int classes = file.U16( 22 ), fields = file.U16( 24 ), namesSize = file.U16( 26 );
		int textSize = file.I32( 28 ), arrays = file.I32( 32 ), instanceSize = file.I32( 36 );
		_exportedGroups = file.U16( 18 );
		_text = file.I32( 4 );
		_instanceData = _text + textSize;
		_arrayData = _instanceData + instanceSize;
		FileGuid = file.Guid( FileGuidAt );

		int namesAt = HeaderSize + imports * ImportSize;
		int fieldsAt = namesAt + namesSize;
		int classesAt = fieldsAt + fields * FieldSize;
		int instancesAt = classesAt + classes * ClassSize;
		int arraysAt = Aligned( instancesAt + instances * InstanceSize, 16 );

		// Fields and types go by the hash of their name.
		var names = NamesByHash( file, namesAt, fieldsAt );
		string NameOf( int hash, string kind ) => names.TryGetValue( hash, out var name ) ? name : $"{kind}_{hash:x8}";
		// The later version has one more flag, below the others.
		int extraFlags = file.U32( 0 ) == Version4 ? 1 : 0;
		ushort Flags( long at ) => (ushort)(file.U16( at ) >> extraFlags);

		Imports = file.Array( HeaderSize, imports, ImportSize, ( f, at ) => new EbxImport( f.Guid( at ), f.Guid( at + GuidSize ) ) ).ToList();
		_fields = file.Array( fieldsAt, fields, FieldSize, ( f, at ) => new EbxFieldDesc( NameOf( f.I32( at ), "field" ), Flags( at + 4 ), f.U16( at + 6 ), f.U32( at + 8 ) ) );
		_classes = file.Array( classesAt, classes, ClassSize, ( f, at ) => new EbxClassDesc( NameOf( f.I32( at ), "class" ), Flags( at + 10 ), f.I32( at + 4 ), f.U8( at + 8 ), f.U8( at + 9 ), f.U16( at + 12 ) ) );
		_instances = file.Array( instancesAt, instances, InstanceSize, ( f, at ) => (f.U16( at ), f.U16( at + 2 )) );
		_arrays = file.Array( arraysAt, arrays, ArraySize, ( f, at ) => new ArrayDesc( f.U32( at ), f.I32( at + 4 ), f.I32( at + 8 ) ) );
	}

	static Dictionary<int, string> NamesByHash( ByteView file, int at, int end )
	{
		var names = new Dictionary<int, string>();
		while ( at < end )
		{
			int size = System.Array.IndexOf( file.Data, (byte)0, at ) - at;
			if ( size < 0 ) size = file.Length - at;

			// Bernstein's hash, with exclusive or.
			int hash = 5381;
			foreach ( byte letter in file.Data.AsSpan( at, size ) ) hash = hash * 33 ^ letter;
			names.TryAdd( hash, file.Text( at, size ) );
			at += size + 1;
		}
		return names;
	}

	static int Aligned( int at, int alignment ) => alignment > 1 ? (at + alignment - 1) / alignment * alignment : at;

	/// <summary>A partition's own guid, without reading the rest.</summary>
	public static Guid ReadFileGuid( byte[] data ) => IsEbx( data ) ? new ByteView( data ).Guid( FileGuidAt ) : throw new InvalidDataException( "Not an EBX file" );

	/// <summary>The guid of a partition's first object, without reading the rest; empty where it isn't exported.</summary>
	public static Guid ReadRootInstanceGuid( byte[] data )
	{
		var reader = new EbxReader( data );
		if ( reader._exportedGroups == 0 || reader._instances.Length == 0 ) return Guid.Empty;
		return reader._file.Guid( Aligned( reader._instanceData, reader._classes[reader._instances[0].ClassRef].Alignment ) );
	}

	public EbxPartition ReadPartition()
	{
		// Every object is made before any is filled in: they point to each other.
		var types = _instances.SelectMany( ( group, i ) => Enumerable.Repeat( (Class: _classes[group.ClassRef], Exported: i < _exportedGroups), group.Count ) ).ToArray();
		_objects = System.Array.ConvertAll( types, t => new EbxObject { Type = t.Class.Name } );

		int at = _instanceData;
		for ( int i = 0; i < types.Length; i++ )
		{
			var (type, exported) = types[i];
			at = Aligned( at, type.Alignment );
			if ( exported )
			{
				_objects[i].InstanceGuid = _file.Guid( at );
				at += GuidSize;
			}

			// Fields are placed as in memory, after an 8 byte header, which the file leaves out of objects aligned to 4.
			if ( type.Alignment == 4 ) at -= 8;
			ReadFields( type, _objects[i], at );
			at += type.Size;
		}
		return new EbxPartition { FileGuid = FileGuid, Objects = _objects.ToList(), Imports = Imports };
	}

	void ReadFields( EbxClassDesc type, EbxObject target, int at )
	{
		foreach ( var field in _fields.AsSpan( type.FieldIndex, type.FieldCount ) )
		{
			// A type's first field can be the type it extends, whose fields are at the places they'd have in its own objects.
			if ( field.FieldType == EbxFieldType.Inherited ) ReadFields( _classes[field.ClassRef], target, at );
			else target.Fields[field.Name] = ReadValue( field, at + (int)field.DataOffset );
		}
	}

	object ReadValue( EbxFieldDesc field, int at )
	{
		Trace?.Invoke( $"{field.FieldType} @ {at}" );
		return field.FieldType switch
		{
			EbxFieldType.Array => ReadArray( _classes[field.ClassRef], _file.I32( at ) ),
			EbxFieldType.Struct => ReadStruct( _classes[field.ClassRef], at ),
			EbxFieldType.Pointer => ReadPointer( _file.U32( at ) ),
			EbxFieldType.String => _file.Text( at, 32 ),
			EbxFieldType.CString or EbxFieldType.FileRef or EbxFieldType.TypeRef => _file.U32( at ) is not NoText and var text ? _file.Text( _text + text ) : "",
			EbxFieldType.Boolean => _file.U8( at ) != 0,
			EbxFieldType.Int8 => (sbyte)_file.U8( at ),
			EbxFieldType.UInt8 => _file.U8( at ),
			EbxFieldType.Int16 => (short)_file.U16( at ),
			EbxFieldType.UInt16 => _file.U16( at ),
			EbxFieldType.Int32 or EbxFieldType.Enum => _file.I32( at ),
			EbxFieldType.UInt32 => _file.U32( at ),
			EbxFieldType.Int64 => _file.I64( at ),
			EbxFieldType.UInt64 or EbxFieldType.ResourceRef => _file.U64( at ),
			EbxFieldType.Float32 => _file.F32( at ),
			EbxFieldType.Float64 => _file.F64( at ),
			EbxFieldType.Guid => _file.Guid( at ),
			EbxFieldType.Sha1 => _file.Sha1( at ),
			_ => null,
		};
	}

	EbxObject ReadStruct( EbxClassDesc type, int at )
	{
		var value = new EbxObject { Type = type.Name };
		ReadFields( type, value, at );
		return value;
	}

	// 0 is no object, and the partition's own count from 1.
	EbxPointer ReadPointer( uint value )
	{
		int index = (int)(value & ~ToImport);
		if ( (value & ToImport) != 0 ) return index < Imports.Count ? new EbxPointer { External = Imports[index] } : EbxPointer.Null;
		return index > 0 && index <= _objects.Length ? new EbxPointer { Internal = _objects[index - 1] } : EbxPointer.Null;
	}

	// An array's type has one field, which says what each of its values is.
	List<object> ReadArray( EbxClassDesc type, int index )
	{
		if ( (uint)index >= (uint)_arrays.Length ) return new List<object>();
		var (offset, count, _) = _arrays[index];
		var element = _fields[type.FieldIndex];
		int at = _arrayData + (int)offset, size = SizeOf( element );

		var values = new List<object>( count );
		for ( int i = 0; i < count; i++ ) values.Add( ReadValue( element, at + i * size ) );
		return values;
	}

	int SizeOf( EbxFieldDesc element ) => element.FieldType switch
	{
		EbxFieldType.Struct => Aligned( _classes[element.ClassRef].Size, _classes[element.ClassRef].Alignment ),
		EbxFieldType.Boolean or EbxFieldType.Int8 or EbxFieldType.UInt8 => 1,
		EbxFieldType.Int16 or EbxFieldType.UInt16 => 2,
		EbxFieldType.Int64 or EbxFieldType.UInt64 or EbxFieldType.Float64 or EbxFieldType.ResourceRef or EbxFieldType.FileRef or EbxFieldType.TypeRef => 8,
		EbxFieldType.Guid or EbxFieldType.BoxedValueRef => GuidSize,
		EbxFieldType.Sha1 => 20,
		EbxFieldType.String => 32,
		_ => 4,
	};
}
