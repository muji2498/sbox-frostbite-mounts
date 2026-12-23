using System;
using System.Collections.Generic;
using System.Linq;

namespace FrostbiteMounts;

/// <summary>
/// Where a level is played.
/// </summary>
sealed class PlayArea
{
	// How far past its outlines, in inches, a level still counts as played.
	public const float Margin = 50 * FrostbiteModelLoader.Scale;

	readonly List<Vector2[]> _outlines;

	public PlayArea( IEnumerable<Vector3[]> areas )
	{
		_outlines = areas.Select( a => a.Select( p => { var v = FrostbiteModelLoader.ConvertPosition( p ); return new Vector2( v.x, v.y ); } ).ToArray() ).ToList();
	}

	public bool Known => _outlines.Count > 0;
	public int Count => _outlines.Count;

	public bool Reaches( BBox bounds )
	{
		if ( !Known ) return true;
		var min = new Vector2( bounds.Mins.x - Margin, bounds.Mins.y - Margin );
		var max = new Vector2( bounds.Maxs.x + Margin, bounds.Maxs.y + Margin );
		foreach ( var outline in _outlines )
		{
			// A corner of the outline in the box, the box's middle in the outline, or an edge across the box.
			if ( Inside( outline, (min + max) / 2 ) ) return true;
			for ( int i = 0; i < outline.Length; i++ )
			{
				var a = outline[i];
				var b = outline[(i + 1) % outline.Length];
				if ( Crosses( a, b, min, max ) ) return true;
			}
		}
		return false;
	}

	static bool Inside( Vector2[] outline, Vector2 p )
	{
		bool inside = false;
		for ( int i = 0, j = outline.Length - 1; i < outline.Length; j = i++ )
		{
			var a = outline[i];
			var b = outline[j];
			if ( (a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x )
				inside = !inside;
		}
		return inside;
	}

	// Whether a segment touches a box, by Liang-Barsky clipping.
	static bool Crosses( Vector2 a, Vector2 b, Vector2 min, Vector2 max )
	{
		float t0 = 0, t1 = 1;
		var d = b - a;
		bool Clip( float p, float q )
		{
			if ( MathF.Abs( p ) < 1e-6f ) return q >= 0;
			float t = q / p;
			if ( p < 0 ) { if ( t > t1 ) return false; if ( t > t0 ) t0 = t; }
			else { if ( t < t0 ) return false; if ( t < t1 ) t1 = t; }
			return true;
		}
		return Clip( -d.x, a.x - min.x ) && Clip( d.x, max.x - a.x ) && Clip( -d.y, a.y - min.y ) && Clip( d.y, max.y - a.y );
	}
}
