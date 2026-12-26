using Frostbite.IO;

namespace Frostbite.Resources;

/// <summary>
/// What every texture header layout shares.
/// </summary>
public abstract class TextureReader : ITextureReader
{
	public abstract uint ResType { get; }

	/// <summary>Where the texture's flags and all that follows them start.</summary>
	protected virtual int Flags => 16;

	/// <summary>Where its group's name is, from the size of its chunk on.</summary>
	protected virtual int Group => 8;

	protected abstract void MapFormat( TextureResource t );

	public TextureResource Read( byte[] data )
	{
		var header = new ByteView( data );
		int chunk = Flags + 12, mips = chunk + 16, after = mips + 15 * 4;
		var t = new TextureResource
		{
			Type = (TextureType)header.U32( 8 ),
			PixelFormat = header.I32( 12 ),
			Flags = header.U16( Flags ),
			Width = header.U16( Flags + 2 ),
			Height = header.U16( Flags + 4 ),
			Depth = header.U16( Flags + 6 ),
			SliceCount = header.U16( Flags + 8 ),
			MipCount = header.U8( Flags + 10 ),
			FirstMip = header.U8( Flags + 11 ),
			ChunkId = header.Guid( chunk ),
			MipSizes = header.Array( mips, 15, 4, ( h, at ) => h.U32( at ) ),
			ChunkSize = header.U32( after ),
			AssetNameHash = header.U32( after + 4 ),
			TextureGroup = header.Text( after + Group, 16 ),
		};
		MapFormat( t );
		return t;
	}
}
