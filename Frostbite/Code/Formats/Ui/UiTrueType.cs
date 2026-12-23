using System;
using System.Collections.Generic;
using System.Text;

namespace Frostbite.Ui;

/// <summary>
/// Reads a TrueType font's outlines into a <see cref="UiFont"/>: its character map, metrics, glyphs (simple and
/// composite) and kerning pairs. Outlines are quadratic, as a movie font's are; lengths are in the font's own units.
/// </summary>
public static class UiTrueType
{
	public static UiFont Read( byte[] data, string name, bool bold = false, bool italic = false )
	{
		if ( data is not { Length: > 12 } ) return null;
		uint version = U32( data, 0 );
		// TrueType outlines only: 1.0 or 'true'; 'OTTO' (CFF) has none of these tables.
		if ( version != 0x00010000 && version != 0x74727565 ) return null;

		var tables = new Dictionary<string, (int Offset, int Length)>();
		int count = U16( data, 4 );
		for ( int i = 0; i < count; i++ )
		{
			int p = 12 + i * 16;
			tables[Encoding.ASCII.GetString( data, p, 4 )] = ((int)U32( data, p + 8 ), (int)U32( data, p + 12 ));
		}
		if ( !tables.TryGetValue( "head", out var head ) || !tables.TryGetValue( "hhea", out var hhea ) || !tables.TryGetValue( "hmtx", out var hmtx )
			|| !tables.TryGetValue( "loca", out var loca ) || !tables.TryGetValue( "glyf", out var glyf ) || !tables.TryGetValue( "cmap", out var cmap )
			|| !tables.TryGetValue( "maxp", out var maxp ) )
			return null;

		int units = U16( data, head.Offset + 18 );
		bool longOffsets = S16( data, head.Offset + 50 ) != 0;
		int glyphCount = U16( data, maxp.Offset + 4 );
		int metrics = U16( data, hhea.Offset + 34 );

		var font = new UiFont
		{
			Name = name,
			Bold = bold,
			Italic = italic,
			Units = units,
			// The game stands a line's gap above it.
			Ascent = S16( data, hhea.Offset + 4 ) + S16( data, hhea.Offset + 8 ),
			Descent = -S16( data, hhea.Offset + 6 ),
			Leading = S16( data, hhea.Offset + 8 ),
		};

		int Advance( int glyph ) => U16( data, hmtx.Offset + Math.Min( glyph, metrics - 1 ) * 4 );
		int GlyphStart( int glyph ) => longOffsets ? (int)U32( data, loca.Offset + glyph * 4 ) : U16( data, loca.Offset + glyph * 2 ) * 2;

		var codes = CharacterMap( data, cmap.Offset );
		foreach ( var (code, glyph) in codes )
		{
			if ( glyph <= 0 || glyph >= glyphCount ) continue;
			var g = new UiGlyph { Code = code, Advance = Advance( glyph ) };
			try { Outline( data, glyf.Offset, GlyphStart, glyph, System.Numerics.Matrix3x2.Identity, g.Outline, 0 ); }
			catch { g.Outline.Clear(); }
			font.Glyphs.TryAdd( code, g );
		}

		if ( tables.TryGetValue( "kern", out var kern ) ) Kerning( data, kern.Offset, codes, font );
		return font;
	}

	// The best Unicode subtable: format 4 (the basic plane) or 12 (all of it), characters to glyph indices.
	static List<(char Code, int Glyph)> CharacterMap( byte[] d, int cmap )
	{
		var result = new List<(char, int)>();
		int tables = U16( d, cmap + 2 );
		int best = -1, bestScore = -1;
		for ( int i = 0; i < tables; i++ )
		{
			int p = cmap + 4 + i * 8;
			int platform = U16( d, p ), encoding = U16( d, p + 2 );
			int offset = cmap + (int)U32( d, p + 4 );
			int format = U16( d, offset );
			int score = format == 12 ? 3 : format == 4 && (platform == 3 && encoding == 1 || platform == 0) ? 2 : -1;
			if ( score > bestScore ) { best = offset; bestScore = score; }
		}
		if ( best < 0 ) return result;

		if ( U16( d, best ) == 4 )
		{
			int segments = U16( d, best + 6 ) / 2;
			int ends = best + 14, starts = ends + segments * 2 + 2, deltas = starts + segments * 2, ranges = deltas + segments * 2;
			for ( int s = 0; s < segments; s++ )
			{
				int end = U16( d, ends + s * 2 ), start = U16( d, starts + s * 2 );
				int delta = S16( d, deltas + s * 2 ), range = U16( d, ranges + s * 2 );
				for ( int c = start; c <= end && c != 0xFFFF; c++ )
				{
					int glyph = range == 0 ? (c + delta) & 0xFFFF
						: U16( d, ranges + s * 2 + range + (c - start) * 2 ) is var g && g != 0 ? (g + delta) & 0xFFFF : 0;
					result.Add( ((char)c, glyph) );
				}
			}
		}
		else
		{
			int groups = (int)U32( d, best + 12 );
			for ( int i = 0; i < groups; i++ )
			{
				int p = best + 16 + i * 12;
				uint start = U32( d, p ), end = U32( d, p + 4 ), glyph = U32( d, p + 8 );
				for ( uint c = start; c <= end && c <= 0xFFFF; c++ ) result.Add( ((char)c, (int)(glyph + c - start)) );
			}
		}
		return result;
	}

	// A glyph's contours, y flipped to point down from the baseline. Points off the curve bend it; two in a row imply an
	// on-curve point midway. A composite glyph places its parts, each moved and scaled.
	static void Outline( byte[] d, int glyf, Func<int, int> start, int glyph, System.Numerics.Matrix3x2 place, List<UiPathSegment> outline, int depth )
	{
		int p = glyf + start( glyph );
		if ( start( glyph + 1 ) == start( glyph ) || depth > 8 ) return;
		int contours = S16( d, p );
		p += 10;
		if ( contours < 0 )
		{
			const int Words = 0x0001, Xy = 0x0002, Scale = 0x0008, More = 0x0020, XyScale = 0x0040, TwoByTwo = 0x0080;
			int flags;
			do
			{
				flags = U16( d, p );
				int part = U16( d, p + 2 );
				p += 4;
				float dx, dy;
				if ( (flags & Words) != 0 ) { dx = S16( d, p ); dy = S16( d, p + 2 ); p += 4; }
				else { dx = (sbyte)d[p]; dy = (sbyte)d[p + 1]; p += 2; }
				if ( (flags & Xy) == 0 ) dx = dy = 0;
				float a = 1, b = 0, c = 0, e = 1;
				if ( (flags & Scale) != 0 ) { a = e = F2Dot14( d, p ); p += 2; }
				else if ( (flags & XyScale) != 0 ) { a = F2Dot14( d, p ); e = F2Dot14( d, p + 2 ); p += 4; }
				else if ( (flags & TwoByTwo) != 0 ) { a = F2Dot14( d, p ); b = F2Dot14( d, p + 2 ); c = F2Dot14( d, p + 4 ); e = F2Dot14( d, p + 6 ); p += 8; }
				var local = new System.Numerics.Matrix3x2( a, b, c, e, dx, dy );
				Outline( d, glyf, start, part, local * place, outline, depth + 1 );
			}
			while ( (flags & More) != 0 );
			return;
		}

		var ends = new int[contours];
		for ( int i = 0; i < contours; i++ ) { ends[i] = U16( d, p ); p += 2; }
		int points = contours == 0 ? 0 : ends[^1] + 1;
		p += 2 + U16( d, p );

		var flagsOf = new byte[points];
		for ( int i = 0; i < points; )
		{
			byte f = d[p++];
			int repeat = (f & 8) != 0 ? d[p++] : 0;
			for ( int r = 0; r <= repeat && i < points; r++ ) flagsOf[i++] = f;
		}
		var xs = new int[points];
		var ys = new int[points];
		int x = 0, y = 0;
		for ( int i = 0; i < points; i++ )
		{
			byte f = flagsOf[i];
			if ( (f & 2) != 0 ) { int v = d[p++]; x += (f & 16) != 0 ? v : -v; }
			else if ( (f & 16) == 0 ) { x += S16( d, p ); p += 2; }
			xs[i] = x;
		}
		for ( int i = 0; i < points; i++ )
		{
			byte f = flagsOf[i];
			if ( (f & 4) != 0 ) { int v = d[p++]; y += (f & 32) != 0 ? v : -v; }
			else if ( (f & 32) == 0 ) { y += S16( d, p ); p += 2; }
			ys[i] = y;
		}

		Vector2 At( int i )
		{
			var v = System.Numerics.Vector2.Transform( new System.Numerics.Vector2( xs[i], ys[i] ), place );
			return new Vector2( v.X, -v.Y );
		}

		int first = 0;
		foreach ( int last in ends )
		{
			int n = last - first + 1;
			if ( n >= 2 ) Contour( n, i => At( first + i ), i => (flagsOf[first + i] & 1) != 0, outline );
			first = last + 1;
		}
	}

	static void Contour( int n, Func<int, Vector2> at, Func<int, bool> onCurve, List<UiPathSegment> outline )
	{
		// Start on a point on the curve, or midway between two off it.
		int s = 0;
		while ( s < n && !onCurve( s ) ) s++;
		Vector2 begin = s < n ? at( s ) : (at( 0 ) + at( 1 )) * 0.5f;
		if ( s == n ) s = 0;
		outline.Add( new UiPathSegment( UiPathKind.Move, begin, begin ) );
		Vector2? control = s < n && !onCurve( s ) ? at( s ) : null;
		for ( int k = 1; k <= n; k++ )
		{
			int i = (s + k) % n;
			var point = k == n ? begin : at( i );
			bool on = k == n || onCurve( i );
			if ( on )
			{
				outline.Add( control is { } c ? new UiPathSegment( UiPathKind.Curve, c, point ) : new UiPathSegment( UiPathKind.Line, point, point ) );
				control = null;
			}
			else if ( control is { } c )
			{
				var mid = (c + point) * 0.5f;
				outline.Add( new UiPathSegment( UiPathKind.Curve, c, mid ) );
				control = point;
			}
			else control = point;
		}
		// Back to the start through an off-curve point left over.
		if ( control is { } last ) outline.Add( new UiPathSegment( UiPathKind.Curve, last, begin ) );
	}

	// The classic kern table's format 0 pairs, by glyph, turned into pairs of characters.
	static void Kerning( byte[] d, int kern, List<(char Code, int Glyph)> codes, UiFont font )
	{
		var charsOf = new Dictionary<int, List<char>>();
		foreach ( var (code, glyph) in codes )
		{
			if ( code > 0x24F ) continue;
			if ( !charsOf.TryGetValue( glyph, out var list ) ) charsOf[glyph] = list = new List<char>();
			list.Add( code );
		}
		int tables = U16( d, kern + 2 ), p = kern + 4;
		for ( int t = 0; t < tables; t++ )
		{
			int length = U16( d, p + 2 ), coverage = U16( d, p + 4 );
			if ( coverage >> 8 == 0 && (coverage & 1) != 0 )
			{
				int pairs = U16( d, p + 6 );
				for ( int i = 0; i < pairs; i++ )
				{
					int q = p + 14 + i * 6;
					if ( !charsOf.TryGetValue( U16( d, q ), out var lefts ) || !charsOf.TryGetValue( U16( d, q + 2 ), out var rights ) ) continue;
					short value = S16( d, q + 4 );
					foreach ( var l in lefts ) foreach ( var r in rights ) font.Kerning[(l, r)] = value;
				}
			}
			p += length;
		}
	}

	static int U16( byte[] d, int p ) => d[p] << 8 | d[p + 1];
	static short S16( byte[] d, int p ) => (short)(d[p] << 8 | d[p + 1]);
	static uint U32( byte[] d, int p ) => (uint)(d[p] << 24 | d[p + 1] << 16 | d[p + 2] << 8 | d[p + 3]);
	static float F2Dot14( byte[] d, int p ) => S16( d, p ) / 16384f;
}
