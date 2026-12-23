using System;
using System.Collections.Generic;
using System.Text;

namespace Frostbite.Ui;

/// <summary>
/// An icon a Scaleform movie draws by frame label: a part of an image the movie loads from outside, at a size, with the
/// point it's placed by (its own origin) measured from its top left.
/// </summary>
public sealed record UiIcon( string Label, string Image, Vector2 Min, Vector2 Max, Vector2 Size, Vector2 Origin );

/// <summary>
/// Reads the icons of a sprite whose frames are labelled after them (Scaleform's icon sheets). Each frame places a shape,
/// directly or in a sprite of its own, whose fill is a part of an external image (Scaleform's DefineSubImage).
/// </summary>
public static class UiIcons
{
	const int End = 0, ShowFrame = 1, DefineShape = 2, PlaceObject2 = 26, DefineShape2 = 22, DefineShape3 = 32, DefineSprite = 39,
		FrameLabel = 43, ExportAssets = 56, PlaceObject3 = 70, DefineShape4 = 83, DefineSubImage = 1008, DefineExternalImage2 = 1009;

	/// <summary>The icons of an exported sprite, by frame label. Empty where it isn't there or can't be read.</summary>
	public static Dictionary<string, UiIcon> Read( UiMovie movie, string sprite )
	{
		var icons = new Dictionary<string, UiIcon>( StringComparer.OrdinalIgnoreCase );
		try
		{
			var body = UiFonts.Body( movie );
			if ( body is null ) return icons;
			var images = new Dictionary<int, string>();
			var parts = new Dictionary<int, (int Image, Vector2 Min, Vector2 Max)>();
			var shapes = new Dictionary<int, (int Bitmap, Vector2 Size, Vector2 Origin)>();
			var sprites = new Dictionary<int, List<(string Label, int Placed)>>();
			var exports = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );

			foreach ( var (type, p, length) in Tags( body, (5 + (body[0] >> 3) * 4 + 7) / 8 + 4, body.Length ) )
			{
				int id = BitConverter.ToUInt16( body, p );
				switch ( type )
				{
					case DefineExternalImage2:
					{
						// Id, format, target size; an export name, then the file name.
						int q = p + 10;
						q += 1 + body[q];
						var file = Encoding.UTF8.GetString( body, q + 1, body[q] ).TrimEnd( '\0' );
						images[id] = file.Contains( '.' ) ? file[..file.LastIndexOf( '.' )] : file;
						break;
					}
					case DefineSubImage:
						parts[id] = (BitConverter.ToUInt16( body, p + 2 ),
							new Vector2( BitConverter.ToUInt16( body, p + 4 ), BitConverter.ToUInt16( body, p + 6 ) ),
							new Vector2( BitConverter.ToUInt16( body, p + 8 ), BitConverter.ToUInt16( body, p + 10 ) ));
						break;
					case DefineShape or DefineShape2 or DefineShape3 or DefineShape4:
						if ( ShapeBitmap( body, p, type ) is { } shape ) shapes[id] = shape;
						break;
					case DefineSprite:
						sprites[id] = Frames( body, p + 4, p + length );
						break;
					case ExportAssets:
					{
						int q = p + 2;
						for ( int i = 0; i < id; i++ )
						{
							int character = BitConverter.ToUInt16( body, q );
							int end = Array.IndexOf( body, (byte)0, q + 2 );
							exports[Encoding.UTF8.GetString( body, q + 2, end - q - 2 )] = character;
							q = end + 1;
						}
						break;
					}
				}
			}

			if ( !exports.TryGetValue( sprite, out var sheet ) || !sprites.TryGetValue( sheet, out var frames ) ) return icons;
			foreach ( var (label, placed) in frames )
			{
				if ( label is null || Resolve( placed, 0 ) is not var (bitmap, size, origin) || !parts.TryGetValue( bitmap, out var part ) || !images.TryGetValue( part.Image, out var image ) ) continue;
				icons.TryAdd( label, new UiIcon( label, image, part.Min, part.Max, size, origin ) );
			}

			// A sprite stands for the first thing it places.
			(int, Vector2, Vector2)? Resolve( int character, int depth )
			{
				if ( shapes.TryGetValue( character, out var shape ) ) return shape;
				if ( depth < 8 && sprites.TryGetValue( character, out var inner ) )
					foreach ( var (_, placed) in inner )
						if ( placed > 0 && Resolve( placed, depth + 1 ) is { } found ) return found;
				return null;
			}
		}
		catch ( Exception ) { }
		return icons;
	}

	static IEnumerable<(int Type, int Start, int Length)> Tags( byte[] body, int p, int end )
	{
		while ( p + 2 <= end )
		{
			int code = BitConverter.ToUInt16( body, p ); p += 2;
			int type = code >> 6, length = code & 0x3F;
			if ( length == 0x3F ) { length = BitConverter.ToInt32( body, p ); p += 4; }
			if ( type == End || p + length > end ) yield break;
			yield return (type, p, length);
			p += length;
		}
	}

	// Each frame's label and the first character it places (0 for none).
	static List<(string Label, int Placed)> Frames( byte[] body, int p, int end )
	{
		var frames = new List<(string, int)>();
		string label = null;
		int placed = 0;
		foreach ( var (type, q, _) in Tags( body, p, end ) )
		{
			switch ( type )
			{
				case FrameLabel:
					label = Encoding.UTF8.GetString( body, q, Array.IndexOf( body, (byte)0, q ) - q );
					break;
				case PlaceObject2 when (body[q] & 2) != 0 && placed == 0:
					placed = BitConverter.ToUInt16( body, q + 3 );
					break;
				// Its second flags byte can add a class name before the character.
				case PlaceObject3 when (body[q] & 2) != 0 && (body[q + 1] & 8) == 0 && placed == 0:
					placed = BitConverter.ToUInt16( body, q + 4 );
					break;
				case ShowFrame:
					frames.Add( (label, placed) );
					label = null;
					placed = 0;
					break;
			}
		}
		return frames;
	}

	// A MATRIX: optional scale and rotation pairs, a translation, each with a 5 bit field size, padded to a byte.
	static int SkipMatrix( byte[] body, int p )
	{
		var bits = new UiFonts.BitReader( body, p );
		for ( int part = 0; part < 2; part++ )
			if ( bits.Unsigned( 1 ) == 1 ) { int n = bits.Unsigned( 5 ); bits.Unsigned( n ); bits.Unsigned( n ); }
		int t = bits.Unsigned( 5 );
		bits.Unsigned( t ); bits.Unsigned( t );
		return bits.Position;
	}

	// A shape's size, where its origin sits from its top left, and the bitmap its first bitmap fill shows; null where a
	// fill before it can't be stepped over.
	static (int Bitmap, Vector2 Size, Vector2 Origin)? ShapeBitmap( byte[] body, int p, int type )
	{
		var bits = new UiFonts.BitReader( body, p + 2 );
		int n = bits.Unsigned( 5 );
		int xMin = bits.Signed( n ), xMax = bits.Signed( n ), yMin = bits.Signed( n ), yMax = bits.Signed( n );
		var size = new Vector2( xMax - xMin, yMax - yMin ) / 20f;
		var origin = new Vector2( -xMin, -yMin ) / 20f;
		int q = bits.Position;
		if ( type == DefineShape4 ) { var edges = new UiFonts.BitReader( body, q ); edges.SkipRect(); q = edges.Position + 1; }

		int count = body[q++];
		if ( count == 0xFF && type != DefineShape ) { count = BitConverter.ToUInt16( body, q ); q += 2; }
		for ( int i = 0; i < count; i++ )
		{
			int fill = body[q++];
			if ( fill is >= 0x40 and <= 0x43 )
			{
				// An id of 0xFFFF fills with no bitmap.
				int bitmap = BitConverter.ToUInt16( body, q );
				if ( bitmap != 0xFFFF ) return (bitmap, size, origin);
				q = SkipMatrix( body, q + 2 );
				continue;
			}
			if ( fill != 0x00 ) return null;
			q += type is DefineShape3 or DefineShape4 ? 4 : 3;
		}
		return null;
	}
}
