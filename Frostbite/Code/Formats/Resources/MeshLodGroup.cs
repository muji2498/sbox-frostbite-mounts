using System;
using System.Collections.Generic;

namespace Frostbite.Resources;

/// <summary>
/// When a mesh's lower levels of detail take over, and when it stops drawing at all.
/// </summary>
/// <param name="Distances">The distances (metres) at which LOD 1, 2... take over.</param>
/// <param name="CullScreenArea">The percentage of the screen below which the mesh isn't drawn; 0 when it always is.</param>
public readonly record struct MeshLodGroup( float[] Distances, float CullScreenArea )
{
	const int Levels = 6;

	public static readonly MeshLodGroup None = new( Array.Empty<float>(), 0 );

	// The group a mesh names; None when it names none.
	public static MeshLodGroup Of( AssetDatabase db, string mesh )
	{
		var asset = db.Ebx.ContainsKey( mesh ) ? db.GetPartition( mesh )?.Root : null;
		if ( asset?["LodGroup"] is not Ebx.EbxPointer { External: { } group } ) return None;
		var name = db.ResolveFileGuid( group.FileGuid, "" );
		var data = name is not null && db.Ebx.ContainsKey( name ) ? db.GetPartition( name )?.Root : null;
		if ( data is null ) return None;

		float scale = asset.Get( "LodScale", 1f );
		if ( !(scale > 0) || !float.IsFinite( scale ) ) scale = 1;
		var distances = new List<float>();
		float last = 0;
		for ( int lod = 1; lod <= Levels; lod++ )
		{
			float d = data.Get( $"Lod{lod}Distance", 0f ) * scale;
			if ( !(d > last) || !float.IsFinite( d ) ) break;
			distances.Add( d );
			last = d;
		}

		float cull = data.Get( "CullScreenArea", 0f );
		if ( !(cull > 0) || !float.IsFinite( cull ) ) cull = 0;
		return new MeshLodGroup( distances.ToArray(), cull );
	}
}
