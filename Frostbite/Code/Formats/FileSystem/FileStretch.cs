using System;
using Frostbite.IO;

namespace Frostbite.FileSystem;

/// <summary>
/// A stretch of a file, read a piece at a time as it's gone through.
/// </summary>
sealed class FileStretch( CasFileSystemBase fs, int file, long start, int length )
{
	// Who reads on is likely to go far, so each piece is twice the last up to a point.
	public const int FirstPiece = 64 * 1024;
	const int LargestPiece = 1024 * 1024;

	DataReader _piece = new( Array.Empty<byte>() );
	int _from, _next = FirstPiece;

	public int Length => length;

	/// <summary>
	/// The stretch's reader, moved to a place, with at least <paramref name="bytes"/> to read there unless the stretch ends before.
	/// </summary>
	public DataReader At( int position, int bytes )
	{
		int end = Math.Min( position + bytes, length );
		if ( position < _from || end > _from + _piece.Length )
		{
			_piece = new DataReader( fs.ReadRaw( file, start + position, Math.Min( Math.Max( bytes, _next ), length - position ) ) );
			_from = position;
			_next = Math.Min( _next * 2, LargestPiece );
		}
		_piece.Position = position - _from;
		return _piece;
	}

	/// <summary>Lets go of the piece it holds.</summary>
	public void Release() => (_piece, _from, _next) = (new( Array.Empty<byte>() ), 0, FirstPiece);
}
