using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Frostbite;

/// <summary>
/// The game's UI text.
/// </summary>
public sealed class Localization
{
	readonly Dictionary<uint, int> _offsets = new();
	readonly byte[] _strings;
	readonly int _data;
	readonly char[] _chars = new char[256];

	Localization( byte[] binary, byte[] histogram )
	{
		int count = BitConverter.ToInt32( binary, 8 );
		int entries = BitConverter.ToInt32( binary, 12 ) + 8;
		_data = BitConverter.ToInt32( binary, 16 ) + 8;
		_strings = binary;
		for ( int k = 0; k < count; k++ )
			_offsets.TryAdd( BitConverter.ToUInt32( binary, entries + k * 8 ), BitConverter.ToInt32( binary, entries + k * 8 + 4 ) );

		for ( int b = 0; b < 256; b++ )
		{
			int mapped = histogram.Length >= 12 + 512 ? BitConverter.ToUInt16( histogram, 12 + b * 2 ) : 0;
			_chars[b] = (char)(mapped != 0 ? mapped : b);
		}
	}

	public static Localization Load( AssetDatabase db, string name = null )
	{
		name ??= db.Conventions.TextDatabase;
		if ( string.IsNullOrEmpty( name ) ) return null;
		try
		{
			var root = db.GetPartition( name )?.Root;
			if ( root?.Type is not ("FsUITextDatabase" or "UITextDatabase") ) return null;
			if ( root["BinaryChunk"] is not Guid binaryGuid || root["HistogramChunk"] is not Guid histogramGuid ) return null;
			var binary = db.GetChunkData( binaryGuid );
			var histogram = db.GetChunkData( histogramGuid );
			if ( binary is null || histogram is null || binary.Length < 20 || BitConverter.ToUInt32( binary, 0 ) != 0x39000 ) return null;
			return new Localization( binary, histogram );
		}
		catch ( Exception )
		{
			return null;
		}
	}

	public string this[string id] => string.IsNullOrEmpty( id ) ? null : this[Hash( id )];

	/// <summary>A string by its id's hash, as assets that refer to text by hash (a LocalizedStringId's StringHash) give it.</summary>
	public string this[uint hash]
	{
		get
		{
			if ( !_offsets.TryGetValue( hash, out var offset ) ) return null;
			var text = new StringBuilder();
			for ( int o = _data + offset; o < _strings.Length && _strings[o] != 0; o++ ) text.Append( _chars[_strings[o]] );
			return text.ToString();
		}
	}

	public static uint Hash( string id )
	{
		uint h = 0xFFFFFFFF;
		foreach ( var c in id ) h = h * 33 + c;
		return h;
	}

	// Only text that's all capitals is changed.
	public static string TitleCase( string text )
	{
		if ( string.IsNullOrEmpty( text ) || text.Any( char.IsLower ) ) return text;
		var small = new HashSet<string> { "of", "the", "a", "an", "and", "in", "on", "at", "to" };
		var words = text.ToLowerInvariant().Split( ' ' );
		for ( int i = 0; i < words.Length; i++ )
			if ( words[i].Length > 0 && (i == 0 || !small.Contains( words[i] )) )
				words[i] = char.ToUpperInvariant( words[i][0] ) + words[i][1..];
		return string.Join( ' ', words );
	}
}
