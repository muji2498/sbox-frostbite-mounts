using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Frostbite.Fb2013;

/// <summary>
/// The objects of a physics resource, as Havok lays them out for a 32 bit machine: where each is and its class, and what their
/// pointers point at, which is kept apart from them. The same objects for a 64 bit one, after these, aren't read. Places are from
/// where the objects start.
/// </summary>
/// <remarks>Adapted from Rime's HavokPhysicsData.</remarks>
sealed class HavokImage
{
	const int DataSection = 2;

	// In a section's header, after its name: where it is, and where in it each list of pointers starts. The objects' own are elsewhere,
	// each list's place counted from the start of them all.
	const int StartAt = 20, PlainPointersEnd = 24, PointersStart = 28, ClassesStart = 32, SectionEnd = 44;

	readonly byte[] _data;
	readonly int _start;
	readonly Dictionary<int, int> _pointers = new();
	readonly SortedList<int, string> _objects = new();
	int[] _sources;

	/// <summary>Where each object starts, in order.</summary>
	public IList<int> Objects => _objects.Keys;

	HavokImage( byte[] data, int start ) => (_data, _start) = (data, start);

	/// <summary>
	/// Reads what's after a resource's own header, given its metadata: the lengths of the header, the two images and what's after them.
	/// Havok's versions differ in where an image has its sections' headers and in how long each is: these are 2012's.
	/// </summary>
	public static HavokImage Read( byte[] data, byte[] meta, int sectionsAt = 64, int sectionSize = 48 )
	{
		if ( data is null || meta is not { Length: >= 16 } ) return null;
		// The header's length can have a flag above it.
		int at = BitConverter.ToInt32( meta, 0 ) & 0xFFFFFF, length32 = BitConverter.ToInt32( meta, 4 ), length64 = BitConverter.ToInt32( meta, 8 );
		if ( length32 <= 0 || (long)at + length32 + length64 > data.Length ) return null;
		int Header( int section, int field ) => BitConverter.ToInt32( data, at + sectionsAt + section * sectionSize + field );
		int names = at + Header( 0, StartAt ), start = at + Header( DataSection, StartAt );
		var image = new HavokImage( data, start );

		// The objects and their classes: where one is, the section its class is in, and where in that its name is.
		for ( int o = start + Header( DataSection, ClassesStart ), end = start + Header( DataSection, SectionEnd ); o + 12 <= end; o += 12 )
		{
			int place = BitConverter.ToInt32( data, o ), name = names + BitConverter.ToInt32( data, o + 8 );
			if ( place < 0 ) break;
			image._objects[place] = Encoding.ASCII.GetString( data, name, Array.IndexOf( data, (byte)0, name ) - name );
		}

		// The pointers, after the lengths of the lists for each image: into arrays, as pairs, then at objects, with a section between.
		int lists = at + length32 + length64 + 2 * sizeof( int ), objects = lists + Header( DataSection, PointersStart ), listsEnd = lists + Header( DataSection, PlainPointersEnd );
		for ( int o = lists; o + 8 <= objects && BitConverter.ToInt32( data, o ) is >= 0 and var from; o += 8 ) image._pointers[from] = BitConverter.ToInt32( data, o + 4 );
		for ( int o = objects; o + 12 <= listsEnd && BitConverter.ToInt32( data, o ) is >= 0 and var from; o += 12 ) image._pointers[from] = BitConverter.ToInt32( data, o + 8 );
		image._sources = image._pointers.Keys.Where( k => image._objects.ContainsKey( image._pointers[k] ) ).Order().ToArray();
		return image;
	}

	/// <summary>An object's class, null where none starts there.</summary>
	public string ClassOf( int at ) => _objects.GetValueOrDefault( at );

	/// <summary>What a pointer points at, -1 for nothing.</summary>
	public int Pointer( int at ) => _pointers.GetValueOrDefault( at, -1 );

	/// <summary>An array: where its first is, and how many there are.</summary>
	public (int At, int Count) List( int at ) => Pointer( at ) is >= 0 and var first ? (first, Int( at + 4 )) : (0, 0);

	/// <summary>The objects that one and what's kept with it point at.</summary>
	public IEnumerable<int> PointedBy( int at )
	{
		int index = _objects.IndexOfKey( at ), end = index + 1 < _objects.Count ? _objects.Keys[index + 1] : int.MaxValue;
		int first = Array.BinarySearch( _sources, at );
		for ( int i = first < 0 ? ~first : first; i < _sources.Length && _sources[i] < end; i++ ) yield return _pointers[_sources[i]];
	}

	public int Int( int at ) => BitConverter.ToInt32( _data, _start + at );
	public uint UInt( int at ) => BitConverter.ToUInt32( _data, _start + at );
	public ushort UShort( int at ) => BitConverter.ToUInt16( _data, _start + at );
	public ulong ULong( int at ) => BitConverter.ToUInt64( _data, _start + at );
	public byte Byte( int at ) => _data[_start + at];
	public float Float( int at ) => BitConverter.ToSingle( _data, _start + at );
	public Vector3 Vector( int at ) => new( Float( at ), Float( at + 4 ), Float( at + 8 ) );
}
