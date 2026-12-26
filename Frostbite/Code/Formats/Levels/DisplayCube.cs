using System;
using Frostbite.Resources;

namespace Frostbite.Levels;

/// <summary>
/// A colour grading cube that takes what a display shows to what it's to show instead: red across, green down, blue through.
/// </summary>
sealed record DisplayCube( byte[] Data, int Size )
{
	public static DisplayCube Read( AssetDatabase db, string name )
	{
		if ( name is null || !db.Res.TryGetValue( name, out var res ) ) return null;
		var header = db.ReadTexture( res );
		var data = db.GetChunkData( header.ChunkId );
		int n = header.Width;
		return header.Type != TextureType.TT_3d || n < 2 || header.Height != n || data is null || data.Length < n * n * n * 4 ? null : new DisplayCube( data, n );
	}

	/// <summary>The cube's code for one, between the eight it has nearest.</summary>
	public Vector3 At( Vector3 code )
	{
		var (x, y, z) = (Place( code.x ), Place( code.y ), Place( code.z ));
		var sum = Vector3.Zero;
		for ( int corner = 0; corner < 8; corner++ )
		{
			float weight = 1;
			int Along( (int Low, float Way) place, int bit )
			{
				bool far = (corner >> bit & 1) != 0;
				weight *= far ? place.Way : 1 - place.Way;
				return place.Low + (far ? 1 : 0);
			}
			int at = ((Along( z, 2 ) * Size + Along( y, 1 )) * Size + Along( x, 0 )) * 4;
			sum += new Vector3( Data[at], Data[at + 1], Data[at + 2] ) * (weight / 255);
		}
		return sum;
	}

	(int Low, float Way) Place( float code )
	{
		float at = Math.Clamp( code, 0, 1 ) * (Size - 1);
		int low = Math.Min( (int)at, Size - 2 );
		return (low, at - low);
	}
}
