using System;
using System.Collections.Generic;

namespace Frostbite.IO;

/// <summary>
/// Frostbite's binary DbObject format.
/// </summary>
public sealed class DbObject
{
	public Dictionary<string, object> Fields { get; }
	public List<object> Items { get; }

	public bool IsList => Items != null;

	DbObject( Dictionary<string, object> fields ) => Fields = fields;
	DbObject( List<object> items ) => Items = items;

	public object this[string key] => Fields != null && Fields.TryGetValue( key, out var v ) ? v : null;

	public bool Has( string key ) => Fields != null && Fields.ContainsKey( key );

	public T Get<T>( string key, T fallback = default )
	{
		var v = this[key];
		if ( v is null ) return fallback;
		if ( v is T t ) return t;
		try { return (T)Convert.ChangeType( v, typeof( T ) ); }
		catch { return fallback; }
	}

	public DbObject GetObject( string key ) => this[key] as DbObject;

	public IEnumerable<DbObject> GetList( string key )
	{
		if ( GetObject( key ) is not { IsList: true } list ) yield break;
		foreach ( var item in list.Items )
			if ( item is DbObject o ) yield return o;
	}

	public IEnumerable<string> GetStringList( string key )
	{
		if ( GetObject( key ) is not { IsList: true } list ) yield break;
		foreach ( var item in list.Items )
			if ( item is string s ) yield return s;
	}

	public static DbObject Read( DataReader r ) => Next( r, out _, out var value ) ? value as DbObject : null;

	// A value is a tag, its name unless the tag's top bit says it has none, and its data. The tag's low 5 bits are its type.
	const int NoName = 0x80, TypeBits = 0x1F;

	// False at the zero tag that ends a list or an object.
	static bool Next( DataReader r, out string name, out object value )
	{
		int tag = r.ReadByte();
		int type = tag & TypeBits;
		(name, value) = ("", null);
		if ( type == 0 ) return false;

		if ( (tag & NoName) == 0 ) name = r.ReadNullTerminatedString();
		value = type switch
		{
			1 => new DbObject( Children( r ).ConvertAll( c => c.Value ) ),
			2 => new DbObject( ByName( Children( r ) ) ),
			6 => r.ReadByte() == 1,
			7 => r.ReadSizedString( r.Read7BitEncodedInt() ),
			8 => r.ReadInt32(),
			9 => r.ReadInt64(),
			11 => r.ReadSingle(),
			12 => r.ReadDouble(),
			15 => r.ReadGuid(),
			16 => r.ReadSha1(),
			19 => r.ReadBytes( r.Read7BitEncodedInt() ),
			_ => throw new InvalidOperationException( $"Unknown DbObject type {type}" ),
		};
		return true;
	}

	// Lists and objects alike: the size of what they hold, then each value in turn.
	static List<(string Name, object Value)> Children( DataReader r )
	{
		long size = r.Read7BitEncodedLong();
		int end = r.Position + (int)size;
		var children = new List<(string, object)>();
		while ( r.Position < end && Next( r, out var name, out var value ) ) children.Add( (name, value) );
		r.Position = end;
		return children;
	}

	static Dictionary<string, object> ByName( List<(string Name, object Value)> children )
	{
		var fields = new Dictionary<string, object>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (name, value) in children ) fields[name] = value;
		return fields;
	}
}
