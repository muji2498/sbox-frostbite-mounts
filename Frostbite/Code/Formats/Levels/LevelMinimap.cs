using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Levels;

/// <summary>
/// A level's minimap: a picture of the level from above, the box in the world it covers (metres: x and z across, y up),
/// and how far the map turns from the world. The picture's right runs along the box's x and its bottom along its z.
/// </summary>
public sealed record LevelMinimap( string Texture, Vector3 Center, Vector3 HalfExtents, float WorldRotation )
{
	/// <summary>The minimap of a level, or null where it has none or it can't be read.</summary>
	public static LevelMinimap Read( AssetDatabase db, string levelName )
	{
		try
		{
			var folder = levelName[..(levelName.LastIndexOf( '/' ) + 1)];
			// A level's minimap textures are its base map and the patches laid over it, such as after an event that changes it:
			// the base map is the one drawn the largest.
			var best = db.FindByRootType( folder, "Minimap2DTextureAsset" )
				.Select( name => db.GetPartition( name ) )
				.Where( p => p?.Root is not null )
				.OrderByDescending( p => Number( p.Root["OutputSize"] ) )
				.ThenByDescending( p => p.Root.GetArray( "Tiles" ).Count( t => Deref( t )?["Texture"] is EbxPointer { External: not null } ) )
				.FirstOrDefault();
			if ( best is null ) return null;

			// The root tile holds the whole map, at the lowest detail.
			var tiles = best.Root.GetArray( "Tiles" );
			int rootTile = (int)Number( best.Root["RootTileIndex"] );
			if ( rootTile < 0 || rootTile >= tiles.Count || Deref( tiles[rootTile] )?["Texture"] is not EbxPointer { External: { } tile } ) return null;
			var texture = db.ResolveFileGuid( tile.FileGuid, folder ) ?? db.ResolveFileGuid( tile.FileGuid, "" );
			if ( texture is null ) return null;

			if ( best.Objects.FirstOrDefault( o => o.Type == "OBBData" ) is not { } box ) return null;
			var center = Vec3( box.GetObject( "Transform" ), "trans" );
			var half = Vec3( box, "HalfExtents" );
			if ( half.x <= 0 || half.z <= 0 ) return null;

			return new LevelMinimap( texture, center, half, ReadWorldRotation( db, levelName ) );
		}
		catch ( Exception ) { return null; }
	}

	// The level's UI description component says how the minimap turns: in the level, or in its description.
	static float ReadWorldRotation( AssetDatabase db, string levelName )
	{
		foreach ( var name in new[] { levelName, LevelReader.DescriptionOf( db, levelName ) } )
		{
			if ( name is null || !db.Ebx.ContainsKey( name ) || db.GetPartition( name ) is not { } part ) continue;
			foreach ( var component in part.Objects.Where( o => o.Type == "UILevelDescriptionComponent" ) )
				if ( component.GetObject( "MinimapData" ) is { } data ) return Number( data["WorldRotation"] );
		}
		return 0;
	}

	static float Number( object value ) => value is float or double or int or uint or long or short or ushort or byte ? Convert.ToSingle( value ) : 0;

	static Vector3 Vec3( EbxObject c, string field ) =>
		c?.GetObject( field ) is { } v ? new Vector3( Number( v["x"] ), Number( v["y"] ), Number( v["z"] ) ) : default;

	static EbxObject Deref( object value ) => value switch
	{
		EbxObject o => o,
		EbxPointer { Internal: { } i } => i,
		_ => null,
	};
}
