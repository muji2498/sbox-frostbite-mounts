using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Frostbite.Ui;

/// <summary>
/// Reads the fonts a Scaleform movie defines (DefineFont2 and DefineFont3 tags): glyph outlines, advances and kerning.
/// </summary>
public static class UiFonts
{
	const int End = 0, DefineFont2 = 48, DefineFont3 = 75;

	/// <summary>The fonts a movie defines, by name. Empty where it defines none or can't be read.</summary>
	public static List<UiFont> Read( UiMovie movie )
	{
		var fonts = new List<UiFont>();
		try
		{
			var body = Body( movie );
			if ( body is null ) return fonts;
			// The frame rect is 5 bits of field size and four fields, then frame rate and count.
			int p = (5 + (body[0] >> 3) * 4 + 7) / 8 + 4;
			while ( p + 2 <= body.Length )
			{
				int code = BitConverter.ToUInt16( body, p ); p += 2;
				int type = code >> 6, length = code & 0x3F;
				if ( length == 0x3F ) { length = BitConverter.ToInt32( body, p ); p += 4; }
				if ( type == End || p + length > body.Length ) break;
				if ( type is DefineFont2 or DefineFont3 && ReadFont( body, p, length, type == DefineFont3 ) is { } font ) fonts.Add( font );
				p += length;
			}
		}
		catch ( Exception ) { }
		return fonts;
	}

	// The movie after its 8 byte header, inflated where it's compressed.
	internal static byte[] Body( UiMovie movie )
	{
		var data = movie.Data;
		if ( !movie.Compressed ) return data[8..];
		// A zlib stream: two header bytes, then deflate.
		using var inflate = new DeflateStream( new MemoryStream( data, 10, data.Length - 10 ), CompressionMode.Decompress );
		var body = new byte[Math.Max( 0, movie.Length - 8 )];
		int read = 0, n;
		while ( read < body.Length && (n = inflate.Read( body, read, body.Length - read )) > 0 ) read += n;
		return read == body.Length ? body : null;
	}

	static UiFont ReadFont( byte[] d, int start, int length, bool font3 )
	{
		int p = start + 2;
		byte flags = d[p++];
		bool layout = (flags & 0x80) != 0, wideOffsets = (flags & 0x08) != 0, wideCodes = (flags & 0x04) != 0;
		p++; // language
		int nameLength = d[p++];
		var name = Encoding.UTF8.GetString( d, p, nameLength ).TrimEnd( '\0' );
		p += nameLength;
		int count = BitConverter.ToUInt16( d, p ); p += 2;

		int table = p;
		int Offset( int i ) => wideOffsets ? BitConverter.ToInt32( d, table + i * 4 ) : BitConverter.ToUInt16( d, table + i * 2 );
		int codeTable = table + Offset( count );

		p = codeTable;
		var codes = new char[count];
		for ( int i = 0; i < count; i++ )
		{
			codes[i] = wideCodes ? (char)BitConverter.ToUInt16( d, p ) : (char)d[p];
			p += wideCodes ? 2 : 1;
		}

		float ascent = 0, descent = 0, leading = 0;
		var advances = new float[count];
		var kerning = new Dictionary<(char, char), float>();
		if ( layout )
		{
			ascent = BitConverter.ToInt16( d, p );
			descent = BitConverter.ToInt16( d, p + 2 );
			leading = BitConverter.ToInt16( d, p + 4 );
			p += 6;
			for ( int i = 0; i < count; i++, p += 2 ) advances[i] = BitConverter.ToInt16( d, p );
			var bits = new BitReader( d, p );
			for ( int i = 0; i < count; i++ ) bits.SkipRect();
			p = bits.Position;
			int pairs = BitConverter.ToUInt16( d, p ); p += 2;
			int record = wideCodes ? 6 : 4;
			for ( int i = 0; i < pairs && p + record <= start + length; i++, p += record )
			{
				char a = wideCodes ? (char)BitConverter.ToUInt16( d, p ) : (char)d[p];
				char b = wideCodes ? (char)BitConverter.ToUInt16( d, p + 2 ) : (char)d[p + 1];
				kerning[(a, b)] = BitConverter.ToInt16( d, p + record - 2 );
			}
		}

		// DefineFont3 outlines are in twentieths of a unit of a 1024 unit em.
		var font = new UiFont
		{
			Name = name,
			Bold = (flags & 0x01) != 0,
			Italic = (flags & 0x02) != 0,
			Units = font3 ? 1024 * 20 : 1024,
			Ascent = ascent,
			Descent = descent,
			Leading = leading,
		};
		foreach ( var (pair, value) in kerning ) font.Kerning[pair] = value;

		for ( int i = 0; i < count; i++ )
		{
			var glyph = new UiGlyph { Code = codes[i], Advance = advances[i] };
			ReadShape( d, table + Offset( i ), glyph.Outline );
			font.Glyphs.TryAdd( glyph.Code, glyph );
		}
		return font;
	}

	// A glyph's shape records: moves, straight edges and curved edges, each relative to the pen but the moves.
	static void ReadShape( byte[] d, int p, List<UiPathSegment> outline )
	{
		var bits = new BitReader( d, p );
		int fillBits = bits.Unsigned( 4 ), lineBits = bits.Unsigned( 4 );
		var pen = Vector2.Zero;
		while ( true )
		{
			if ( bits.Unsigned( 1 ) == 0 )
			{
				int states = bits.Unsigned( 5 );
				if ( states == 0 ) return;
				if ( (states & 0x01) != 0 )
				{
					int n = bits.Unsigned( 5 );
					pen = new Vector2( bits.Signed( n ), bits.Signed( n ) );
					outline.Add( new UiPathSegment( UiPathKind.Move, pen, pen ) );
				}
				if ( (states & 0x02) != 0 ) bits.Unsigned( fillBits );
				if ( (states & 0x04) != 0 ) bits.Unsigned( fillBits );
				if ( (states & 0x08) != 0 ) bits.Unsigned( lineBits );
				if ( (states & 0x10) != 0 ) return; // new style tables: not used by glyphs
				continue;
			}

			bool straight = bits.Unsigned( 1 ) == 1;
			int size = bits.Unsigned( 4 ) + 2;
			if ( straight )
			{
				float dx = 0, dy = 0;
				if ( bits.Unsigned( 1 ) == 1 ) { dx = bits.Signed( size ); dy = bits.Signed( size ); }
				else if ( bits.Unsigned( 1 ) == 1 ) dy = bits.Signed( size );
				else dx = bits.Signed( size );
				pen += new Vector2( dx, dy );
				outline.Add( new UiPathSegment( UiPathKind.Line, pen, pen ) );
			}
			else
			{
				var control = pen + new Vector2( bits.Signed( size ), bits.Signed( size ) );
				pen = control + new Vector2( bits.Signed( size ), bits.Signed( size ) );
				outline.Add( new UiPathSegment( UiPathKind.Curve, control, pen ) );
			}
		}
	}

	internal struct BitReader
	{
		readonly byte[] _d;
		int _bit;

		public BitReader( byte[] d, int p ) { _d = d; _bit = p * 8; }

		/// <summary>The next whole byte.</summary>
		public int Position => (_bit + 7) / 8;

		public int Unsigned( int n )
		{
			int v = 0;
			for ( int i = 0; i < n; i++, _bit++ ) v = (v << 1) | ((_d[_bit >> 3] >> (7 - (_bit & 7))) & 1);
			return v;
		}

		public int Signed( int n )
		{
			if ( n == 0 ) return 0;
			int v = Unsigned( n );
			return (v & (1 << (n - 1))) != 0 ? v - (1 << n) : v;
		}

		public void SkipRect()
		{
			_bit = Position * 8;
			int n = Unsigned( 5 );
			_bit += n * 4;
			_bit = Position * 8;
		}
	}
}
