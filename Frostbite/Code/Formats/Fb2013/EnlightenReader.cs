using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Frostbite.IO;
using Frostbite.Levels;

namespace Frostbite.Fb2013;

/// <summary>
/// Enlighten's light as this generation keeps it, in two resources: a scene's database has the sets its probes come in,
/// and the static database the light baked into them, one set's probes after another's. Based on Rime's Enlighten readers.
/// </summary>
public sealed class EnlightenReader : IBakedLightReader
{
	// In the scene's database. Its pointers are offsets into it.
	const int SetCountAt = 0x2C, SetsAt = 0x30, SetSize = 0xF0;

	// In a set. Its transforms are four rows, of four floats each.
	const int WorldAt = 0x10, LocalAt = 0x50, MinsAt = 0x90, MaxsAt = 0xA0, BlendAt = 0xB0, CountsAt = 0xB4, PriorityAt = 0xC0, ProbeCountAt = 0xC4,
		FirstProbeAt = 0xC8, ScatteredAt = 0xCC, CellsAt = 0xD0;

	// In the static database.
	const int LightCountAt = 8, LightsAt = 12, LightSize = 64;

	// The static resource's meta starts with whether it holds any light: a level whose light is all live has an empty one.
	const int EnabledAt = 0;

	// A grid whose cells are wider than this, in metres, covers open ground, unless its probes see less of the sky than a
	// hall's do.
	const float WideCell = 14, HallSky = 0.15f;

	public IReadOnlyList<BakedProbeGrid> ReadProbes( AssetDatabase db, LevelBakedLight baked )
	{
		if ( Resource( db, baked.Light ) is not { } lightInfo || Resource( db, baked.Scene ) is not { } sceneInfo ) return Array.Empty<BakedProbeGrid>();
		if ( lightInfo.ResMeta is not { Length: >= 4 } meta || new ByteView( meta ).U32( EnabledAt ) == 0 ) return Array.Empty<BakedProbeGrid>();

		var probes = ReadLight( new ByteView( db.GetResData( lightInfo ) ) );
		var scene = new ByteView( db.GetResData( sceneInfo ) );
		var grids = new List<(int Priority, BakedProbeGrid Grid)>();
		int count = scene.I32( SetCountAt );
		long sets = scene.I64( SetsAt );
		for ( int i = 0; i < count; i++ )
		{
			long at = sets + (long)i * SetSize;
			if ( ReadGrid( scene, at, probes ) is { } grid ) grids.Add( (scene.I32( at + PriorityAt ), grid) );
		}
		return grids.OrderByDescending( g => g.Priority ).Select( g => g.Grid ).ToList();
	}

	static ResAssetInfo Resource( AssetDatabase db, string asset ) =>
		db.GetPartition( asset )?.Root?["DatabaseResource"] is ulong rid ? db.ResByRid.GetValueOrDefault( rid ) : null;

	// After a vector for each colour is one like them for how much of the sky is seen.
	static BakedProbe[] ReadLight( ByteView data ) => data.Array( data.I64( LightsAt ), data.I32( LightCountAt ), LightSize,
		( view, at ) => new BakedProbe( Vector( view, at ), Vector( view, at + 16 ), Vector( view, at + 32 ), Math.Clamp( view.F32( at + 52 ) + view.F32( at + 60 ), 0, 1 ) ) );

	// Null for the sets that aren't rooms: probes standing where single objects do, the ones of priority 0, which cover the
	// whole map for whatever no other set covers, and the open ground's.
	static BakedProbeGrid ReadGrid( ByteView scene, long at, BakedProbe[] probes )
	{
		if ( scene.U8( at + ScatteredAt ) != 0 || scene.I32( at + PriorityAt ) <= 0 ) return null;
		int x = scene.I32( at + CountsAt ), y = scene.I32( at + CountsAt + 4 ), z = scene.I32( at + CountsAt + 8 );
		int first = scene.I32( at + FirstProbeAt ), count = scene.I32( at + ProbeCountAt );
		if ( first < 0 || count <= 0 || (long)first + count > probes.Length ) throw new InvalidDataException( $"probes {first} to {first + count} of {probes.Length}" );
		var cells = scene.Array( scene.I64( at + CellsAt ), checked(x * y * z), 4, ( view, cell ) => view.I32( cell ) );
		foreach ( int cell in cells )
			if ( cell < 0 || cell >= count ) throw new InvalidDataException( $"probe {cell} of a set of {count}" );

		var (world, mins, maxs) = (Rows( scene, at + WorldAt ), Position( scene, at + MinsAt ), Position( scene, at + MaxsAt ));
		float wide = MathF.Max( world.TransformNormal( new Vector3( (maxs.x - mins.x) / x, 0, 0 ) ).Length,
			world.TransformNormal( new Vector3( 0, 0, (maxs.z - mins.z) / z ) ).Length );
		if ( wide > WideCell && cells.Average( cell => probes[first + cell].Sky ) > HallSky ) return null;

		return new BakedProbeGrid
		{
			World = world,
			Local = Rows( scene, at + LocalAt ),
			Mins = mins,
			Maxs = maxs,
			Blend = scene.F32( at + BlendAt ),
			CountX = x,
			CountY = y,
			CountZ = z,
			Cells = cells,
			Probes = probes[first..(first + count)],
		};
	}

	static Vector3 Position( ByteView view, long at ) => new( view.F32( at ), view.F32( at + 4 ), view.F32( at + 8 ) );
	static Vector4 Vector( ByteView view, long at ) => new( view.F32( at ), view.F32( at + 4 ), view.F32( at + 8 ), view.F32( at + 12 ) );

	// Right, up, forward and where it stands; what's fourth in each isn't part of it.
	static Matrix Rows( ByteView view, long at )
	{
		var (right, up, forward, place) = (Position( view, at ), Position( view, at + 16 ), Position( view, at + 32 ), Position( view, at + 48 ));
		return new Matrix( right.x, right.y, right.z, 0, up.x, up.y, up.z, 0, forward.x, forward.y, forward.z, 0, place.x, place.y, place.z, 1 );
	}
}
