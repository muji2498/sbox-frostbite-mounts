using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.IO;

namespace Frostbite.FileSystem;

/// <summary>
/// A non-CAS bundle stored whole: its assets' blocks follow its header, in the order it lists them.
/// </summary>
public sealed class WholeBundle
{
	readonly CasFileSystemBase _fs;
	readonly int _length;
	readonly long[] _sizes;
	// Where each asset starts as far as they've been gone through, and the one after.
	readonly List<int> _starts = new() { 0 };

	public int File { get; }
	/// <summary>Where in the file its assets start.</summary>
	public long Data { get; }

	WholeBundle( CasFileSystemBase fs, int file, long data, int length, long[] sizes ) => (_fs, File, Data, _length, _sizes) = (fs, file, data, length, sizes);

	/// <summary>
	/// Reads the header of a bundle, of which <paramref name="start"/> has been read already. Its assets are known by their turn
	/// in it, for <see cref="Place"/> to find.
	/// </summary>
	public static BundleData Read( CasFileSystemBase fs, int index, in DataRef at, DataReader start, out WholeBundle whole )
	{
		var header = fs.ReadStart( at, start, BinaryBundle.HeaderSize( start ) );
		var bundle = BinaryBundle.Read( header );
		int asset = 0;
		foreach ( var e in bundle.Ebx ) e.Data = DataRef.Listed( index, asset++ );
		foreach ( var e in bundle.Res ) e.Data = DataRef.Listed( index, asset++ );
		foreach ( var c in bundle.Chunks ) c.Data = DataRef.Listed( index, asset++ );

		var sizes = bundle.Ebx.Select( e => (long)e.OriginalSize ).Concat( bundle.Res.Select( e => (long)e.OriginalSize ) ).Concat( bundle.Chunks.Select( c => c.OriginalSize ) );
		whole = new WholeBundle( fs, at.File, at.Offset + header.Length, at.Size - header.Length, sizes.ToArray() );

		int data = start.Offset + header.Length;
		whole.GoPast( asset - 1, position =>
		{
			start.Offset = data + position;
			return start.Remaining >= CasBlocks.LongestHeader ? start : null;
		} );
		return bundle;
	}

	/// <summary>Where an asset is, which takes going through the blocks of those before it.</summary>
	public DataRef Place( int asset )
	{
		var blocks = new FileStretch( _fs, File, Data, _length );
		GoPast( asset, position => blocks.At( position, CasBlocks.LongestHeader ) );
		return DataRef.Raw( File, Data + _starts[asset], _starts[asset + 1] - _starts[asset] );
	}

	// Goes through blocks up to the end of an asset, or as far as there's a reader at them.
	void GoPast( int asset, Func<int, DataReader> readerAt )
	{
		while ( _starts.Count <= asset + 1 )
		{
			// An asset is as many blocks as hold its size.
			int at = _starts[^1];
			for ( long left = _sizes[_starts.Count - 1]; left > 0 && _length - at >= CasBlocks.BlockHeaderSize; )
			{
				if ( readerAt( at ) is not { } reader ) return;
				var block = CasBlocks.BlockSize( reader );
				at += block.Stored;
				left -= block.Decompressed;
			}
			_starts.Add( at );
		}
	}
}
