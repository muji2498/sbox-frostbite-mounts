using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;
using Frostbite.FileSystem;
using Frostbite.IO;

namespace Frostbite;

public sealed partial class AssetDatabase
{
	/// <summary>The largest mip of a texture that's drawn.</summary>
	public int DrawnMip( string name, Resources.TextureResource header ) => header.MipWithin( Conventions.MaxSizeFor( name ) );

	/// <summary>A texture's texels from one of its mips on, and the header they go with. The larger mips are most of its data, and are left unread.</summary>
	public (Resources.TextureResource Header, byte[] Data) ReadTexels( Resources.TextureResource header, int mip ) =>
		PartFrom( header, mip ) is { } part ? (header.From( mip ), TakeAhead( part ) ?? Decode( part )) : (header, GetChunkData( header.ChunkId ));

	// A chunk from some way into it on.
	readonly record struct ChunkPart( Guid Id, long From );

	// Null for all of it. A cube has all of a face's mips before the next one's, so it's read whole.
	static ChunkPart? PartFrom( Resources.TextureResource header, int mip ) =>
		mip > 0 && header.Type is Resources.TextureType.TT_2d or Resources.TextureType.TT_2dArray && header.OffsetOf( mip ) is > 0 and var from ? new ChunkPart( header.ChunkId, from ) : null;

	/// <summary>A texture's data likewise, read for itself: what's been read ahead stays for whoever loads the texture.</summary>
	public (Resources.TextureResource Header, byte[] Data) ReadOwnTexels( Resources.TextureResource header, int mip ) =>
		PartFrom( header, mip ) is { } part ? (header.From( mip ), Decode( part )) : (header, Decode( (object)header.ChunkId ));

	byte[] Decode( ChunkPart part )
	{
		if ( !Chunks.TryGetValue( part.Id, out var chunk ) ) return null;
		if ( chunk.End is { } end && part.From >= end.Offset ) return FileSystem.GetDataFrom( end.Data, part.From - end.Offset, out _, out _ );
		var data = FileSystem.GetDataFrom( chunk.Data, part.From, out int storedBefore, out long decodedBefore );
		LearnEnd( chunk, storedBefore, decodedBefore );
		return data;
	}

	Dictionary<Guid, string> _textureByInstanceGuid;
	readonly object _textureIndexLock = new();

	// TextureAsset root instance guid to texture name; shader block depots reference textures by that guid.
	public Dictionary<Guid, string> TextureByInstanceGuid
	{
		get
		{
			lock ( _textureIndexLock )
			{
				if ( _textureByInstanceGuid != null ) return _textureByInstanceGuid;

				var map = new Dictionary<Guid, string>();
				foreach ( var res in Res.Values )
				{
					if ( !IsTexture( res ) ) continue;
					if ( !Ebx.TryGetValue( res.Name, out var ebx ) ) continue;

					try
					{
						var data = GetEbxData( ebx );
						var guid = EbxReader.ReadRootInstanceGuid( data );
						if ( guid != Guid.Empty ) map.TryAdd( guid, res.Name );
					}
					catch { }
				}

				Log?.Invoke( $"Indexed {map.Count} texture guids" );
				return _textureByInstanceGuid = map;
			}
		}
	}

	Dictionary<string, List<string>> _texturesByFolder;
	readonly object _folderLock = new();

	// Textures next to an asset, for games whose meshes don't reference their textures.
	public IEnumerable<string> TexturesNear( string assetName )
	{
		lock ( _folderLock )
		{
			if ( _texturesByFolder is null )
			{
				_texturesByFolder = new( StringComparer.OrdinalIgnoreCase );
				foreach ( var r in Res.Values )
				{
					if ( !IsTexture( r ) ) continue;
					int slash = r.Name.LastIndexOf( '/' );
					var folder = slash > 0 ? r.Name[..slash] : "";
					if ( !_texturesByFolder.TryGetValue( folder, out var list ) ) _texturesByFolder[folder] = list = new();
					list.Add( r.Name );
				}
			}
		}

		int s = assetName.LastIndexOf( '/' );
		var own = s > 0 ? assetName[..s] : "";
		int ps = own.LastIndexOf( '/' );
		var parent = ps > 0 ? own[..ps] : "";

		// A reworked asset's folder keeps using its first version's textures.
		var unversioned = own.TrimEnd( '0', '1', '2', '3', '4', '5', '6', '7', '8', '9', '_' );
		if ( unversioned == own || unversioned.EndsWith( '/' ) ) unversioned = null;

		foreach ( var folder in new[] { own, own + "/textures", own + "/texture", unversioned, parent, parent + "/textures" } )
			if ( folder is not null && _texturesByFolder.TryGetValue( folder, out var list ) )
				foreach ( var t in list ) yield return t;
	}
}
