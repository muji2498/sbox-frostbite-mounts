using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace Frostbite.Video;

/// <summary>
/// A movie in EA's container: chunks of a tag and a size, MVhd's the picture's format and each MV0K and MV0F a frame.
/// Its sound, if it has any, is in chunks of other tags.
/// </summary>
public sealed class EaMovie
{
	public int Width { get; private init; }
	public int Height { get; private init; }
	public float FrameRate { get; private init; }
	public byte[] Data { get; private init; }

	/// <summary>
	/// Where the frames lie in the data. The first is a key frame.
	/// </summary>
	public List<(int At, int Length)> Frames { get; } = new();

	const int HeaderSize = 32;

	/// <summary>
	/// Reads a movie's layout; null, with why, when it isn't one that can be decoded.
	/// </summary>
	public static EaMovie Read( byte[] data, out string why )
	{
		EaMovie movie = null;
		int at = 0;
		while ( at + 8 <= data.Length )
		{
			var tag = System.Text.Encoding.ASCII.GetString( data, at, 4 );
			int size = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( at + 4 ) );
			if ( size < 8 || size > data.Length - at ) break;
			if ( tag == "MVhd" && size >= HeaderSize )
			{
				var codec = System.Text.Encoding.ASCII.GetString( data, at + 8, 4 );
				if ( codec != "vp60" ) { why = $"its video is {codec}"; return null; }
				var header = data.AsSpan( at, size );
				uint rate = BinaryPrimitives.ReadUInt32LittleEndian( header[24..] ), per = BinaryPrimitives.ReadUInt32LittleEndian( header[28..] );
				movie = new EaMovie
				{
					Data = data,
					Width = BinaryPrimitives.ReadUInt16LittleEndian( header[12..] ),
					Height = BinaryPrimitives.ReadUInt16LittleEndian( header[14..] ),
					FrameRate = rate > 0 && per > 0 ? (float)rate / per : 30,
				};
			}
			else if ( movie is not null && (tag == "MV0K" || tag == "MV0F" && movie.Frames.Count > 0) ) movie.Frames.Add( (at + 8, size - 8) );
			at += size;
		}
		why = movie is null ? "it has no video" : movie.Frames.Count == 0 ? "it has no frames" : null;
		return why is null ? movie : null;
	}
}
