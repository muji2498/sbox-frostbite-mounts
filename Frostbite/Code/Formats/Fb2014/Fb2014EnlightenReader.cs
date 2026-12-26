using System;
using System.Collections.Generic;
using Frostbite.Fb2013;
using Frostbite.IO;
using Frostbite.Levels;

namespace Frostbite.Fb2014;

/// <summary>
/// Enlighten's light as the 2014 games keep it: a probe has nine rows of red, green, blue and how much of the sky is seen,
/// the lightmap is one texture of the light's colours, and its meshes are found by their keys, each with a list of places.
/// </summary>
public sealed class Fb2014EnlightenReader : EnlightenReader
{
	protected override int SetCountAt => 0x34;
	protected override int SetsAt => 0x38;

	protected override string BrightnessField => "StaticIrradianceTexture";
	protected override string SharesField => null;
	protected override bool UnscaledKeys => true;

	// In the scene's database, and in a mesh there.
	const int MeshCountAt = 0x10, MeshesAt = 0x18, MeshSize = 32, PlacesAt = 8;

	// A probe's rows: the light on average, what a surface facing along x, y and z gets more of it, and five of finer detail.
	const int Row = 16, LightSize = 9 * Row;

	protected override IEnumerable<(uint Key, LightmapPlace Place)> ReadPlaces( ByteView scene ) =>
		scene.Array( scene.I64( MeshesAt ), scene.I32( MeshCountAt ), MeshSize, ( view, at ) => (view.U32( at ), ReadPlace( view, view.I64( at + PlacesAt ) )) );

	protected override BakedProbe[] ReadLight( ByteView data ) => data.Array( data.I64( LightsAt ), data.I32( LightCountAt ), LightSize, ( view, at ) =>
	{
		var (mean, x, y, z) = (Vector( view, at ), Vector( view, at + Row ), Vector( view, at + 2 * Row ), Vector( view, at + 3 * Row ));
		return new BakedProbe( new( x.x, y.x, z.x, mean.x ), new( x.y, y.y, z.y, mean.y ), new( x.z, y.z, z.z, mean.z ), Math.Clamp( mean.w + y.w, 0, 1 ) );
	} );
}
