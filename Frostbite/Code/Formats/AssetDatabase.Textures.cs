using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;
using Frostbite.FileSystem;
using Frostbite.IO;

namespace Frostbite;

public sealed partial class AssetDatabase
{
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
