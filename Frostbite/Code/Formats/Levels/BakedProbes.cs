using System;
using System.Collections.Generic;
using System.Linq;

namespace Frostbite.Levels;

/// <summary>
/// The light round a point: of each colour, a surface facing n gets its x, y and z along n plus its w, which is what
/// comes in on average. Sky is how much of the sky a floor there sees, whose light the colours have in them.
/// </summary>
public readonly record struct BakedProbe( Vector4 Red, Vector4 Green, Vector4 Blue, float Sky )
{
	public Vector3 Mean => new( Red.w, Green.w, Blue.w );

	public static BakedProbe operator +( BakedProbe a, BakedProbe b ) => new( a.Red + b.Red, a.Green + b.Green, a.Blue + b.Blue, a.Sky + b.Sky );
	public static BakedProbe operator *( BakedProbe a, float share ) => new( a.Red * share, a.Green * share, a.Blue * share, a.Sky * share );
}

/// <summary>
/// A box of a level split into cells, each with the probe that stands for it. Cells inside a wall share one from beside it.
/// </summary>
public sealed class BakedProbeGrid
{
	/// <summary>From the space Mins and Maxs are in to the level's.</summary>
	public Matrix World { get; init; }
	public Matrix Local { get; init; }
	public Vector3 Mins { get; init; }
	public Vector3 Maxs { get; init; }

	/// <summary>How far inside its sides, in metres, it gives way to the grids it counts over.</summary>
	public float Blend { get; init; }

	public int CountX { get; init; }
	public int CountY { get; init; }
	public int CountZ { get; init; }

	/// <summary>The place of each cell's probe in Probes, along x first, then y, then z.</summary>
	public int[] Cells { get; init; }
	public BakedProbe[] Probes { get; init; }

	public IEnumerable<Vector3> Corners => Enumerable.Range( 0, 8 ).Select( i => World.Transform( new Vector3(
		(i & 1) == 0 ? Mins.x : Maxs.x, (i & 2) == 0 ? Mins.y : Maxs.y, (i & 4) == 0 ? Mins.z : Maxs.z ) ) );

	/// <summary>The light at a point of the level, and how much of it counts over other grids; 0 outside.</summary>
	public BakedProbe Sample( Vector3 position, out float weight )
	{
		weight = 0;
		var p = Local.Transform( position );
		if ( p.x < Mins.x || p.y < Mins.y || p.z < Mins.z || p.x > Maxs.x || p.y > Maxs.y || p.z > Maxs.z ) return default;

		var size = Maxs - Mins;
		var inside = new Vector3( MathF.Min( p.x - Mins.x, Maxs.x - p.x ), MathF.Min( p.y - Mins.y, Maxs.y - p.y ), MathF.Min( p.z - Mins.z, Maxs.z - p.z ) );
		float edge = MathF.Min( World.TransformNormal( new Vector3( inside.x, 0, 0 ) ).Length,
			MathF.Min( World.TransformNormal( new Vector3( 0, inside.y, 0 ) ).Length, World.TransformNormal( new Vector3( 0, 0, inside.z ) ).Length ) );
		// Never quite 0, so that a point on a side is still lit.
		weight = Blend > 0 ? Math.Clamp( edge / Blend, 0.001f, 1 ) : 1;

		// Probes stand in the middle of their cells.
		var (x0, x1, fx) = Between( (p.x - Mins.x) / size.x, CountX );
		var (y0, y1, fy) = Between( (p.y - Mins.y) / size.y, CountY );
		var (z0, z1, fz) = Between( (p.z - Mins.z) / size.z, CountZ );
		BakedProbe Row( int y, int z ) => At( x0, y, z ) * (1 - fx) + At( x1, y, z ) * fx;
		return (Row( y0, z0 ) * (1 - fy) + Row( y1, z0 ) * fy) * (1 - fz) + (Row( y0, z1 ) * (1 - fy) + Row( y1, z1 ) * fy) * fz;
	}

	BakedProbe At( int x, int y, int z ) => Probes[Cells[(z * CountY + y) * CountX + x]];

	static (int From, int To, float Share) Between( float along, int count )
	{
		float at = Math.Clamp( along * count - 0.5f, 0, count - 1 );
		int from = (int)at;
		return (from, Math.Min( from + 1, count - 1 ), at - from);
	}
}

/// <summary>
/// The probes a level's light was baked into, indoors and wherever else it varies from room to room.
/// </summary>
public sealed class BakedProbes
{
	/// <summary>Where grids overlap, the first counts.</summary>
	public IReadOnlyList<BakedProbeGrid> Grids { get; }

	public BakedProbes( IReadOnlyList<BakedProbeGrid> grids ) => Grids = grids;

	/// <summary>The light at a point of the level; null where no grid reaches.</summary>
	public BakedProbe? Sample( Vector3 position )
	{
		BakedProbe light = default;
		float left = 1;
		foreach ( var grid in Grids )
		{
			var probe = grid.Sample( position, out float weight );
			if ( weight <= 0 ) continue;
			light += probe * (left * weight);
			left *= 1 - weight;
			if ( left <= 0 ) break;
		}
		return left < 1 ? light * (1 / (1 - left)) : null;
	}
}
