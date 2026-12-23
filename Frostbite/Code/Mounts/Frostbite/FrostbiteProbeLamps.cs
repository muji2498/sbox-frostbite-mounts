using System;
using System.Collections.Generic;
using System.Linq;

namespace FrostbiteMounts;

/// <summary>
/// The lamps that light what a light probe's rays land on: the scene's point and spot lights whose light bounces, as they
/// stand when it's made, sorted by the cells they reach. Nothing in it changes after, so any thread can ask it.
/// </summary>
sealed class FrostbiteProbeLamps
{
	// Inches across a cell.
	const float CellSize = 300;

	// A light's color is how bright it is this far off, in inches, at an attenuation of one, and it's no brighter nearer.
	const float AttenuationDistance = 100;

	// A lamp that reaches more cells than this is asked about everywhere.
	const int MostCells = 4096;

	readonly record struct Lamp( Vector3 Position, Vector3 Forward, Vector3 Color, float Quadratic, float Truncation, float RadiusSquared, float CosOuter, float CosInner );

	readonly List<Lamp> _lamps = new();
	readonly List<int> _everywhere = new();
	readonly Dictionary<Vector3Int, List<int>> _cells = new();

	public FrostbiteProbeLamps( Scene scene )
	{
		foreach ( var light in scene.GetAllComponents<Light>().Where( l => l.Active && l.GameObject.Tags.Has( FrostbiteLevelLoader.BouncingLight ) ) )
		{
			var (radius, attenuation, outer, inner) = light switch
			{
				PointLight point => (point.Radius, point.Attenuation, 180f, 180f),
				SpotLight spot => (spot.Radius, spot.Attenuation, spot.ConeOuter, spot.ConeInner),
				_ => default,
			};
			if ( radius <= 0 || attenuation <= 0 ) continue;

			float quadratic = attenuation / (AttenuationDistance * AttenuationDistance);
			var at = light.WorldPosition;
			_lamps.Add( new Lamp( at, light.WorldRotation.Forward, new Vector3( light.LightColor.r, light.LightColor.g, light.LightColor.b ) * light.Intensity,
				quadratic, 1 / (quadratic * radius * radius), radius * radius, MathF.Cos( outer.DegreeToRadian() ), MathF.Cos( inner.DegreeToRadian() ) ) );
			Place( _lamps.Count - 1, at, radius );
		}
	}

	static Vector3Int CellOf( Vector3 at ) => new( (int)MathF.Floor( at.x / CellSize ), (int)MathF.Floor( at.y / CellSize ), (int)MathF.Floor( at.z / CellSize ) );

	void Place( int lamp, Vector3 at, float radius )
	{
		var (from, to) = (CellOf( at - radius ), CellOf( at + radius ));
		if ( (to.x - from.x + 1f) * (to.y - from.y + 1f) * (to.z - from.z + 1f) > MostCells ) { _everywhere.Add( lamp ); return; }
		for ( int x = from.x; x <= to.x; x++ )
			for ( int y = from.y; y <= to.y; y++ )
				for ( int z = from.z; z <= to.z; z++ )
				{
					if ( !_cells.TryGetValue( new Vector3Int( x, y, z ), out var cell ) ) _cells[new Vector3Int( x, y, z )] = cell = new();
					cell.Add( lamp );
				}
	}

	/// <summary>
	/// The light a surface gets from the lamps, were only one of them there: picked by how much each gives, for the caller to
	/// see whether it's in sight, and given for all of them. Over many rays that comes to what they all give.
	/// </summary>
	public (Vector3 Light, Vector3 From)? Pick( Vector3 position, Vector3 normal, float random )
	{
		_cells.TryGetValue( CellOf( position ), out var near );
		float total = 0, picked = 0;
		var (light, from) = (Vector3.Zero, Vector3.Zero);
		for ( int i = 0; i < (near?.Count ?? 0) + _everywhere.Count; i++ )
		{
			var lamp = _lamps[near is not null && i < near.Count ? near[i] : _everywhere[i - (near?.Count ?? 0)]];
			var given = Given( lamp, position, normal );
			float share = given.x + given.y + given.z;
			if ( share <= 0 ) continue;
			total += share;
			// Keeping each with its share of what's been seen so far leaves every one its share of the whole.
			if ( random * total >= share ) { random = (random * total - share) / (total - share); continue; }
			random = random * total / share;
			(light, from, picked) = (given, lamp.Position, share);
		}
		return picked > 0 ? (light * (total / picked), from) : null;
	}

	static Vector3 Given( in Lamp lamp, Vector3 position, Vector3 normal )
	{
		var to = lamp.Position - position;
		float squared = to.LengthSquared;
		if ( squared >= lamp.RadiusSquared || squared < 1 ) return default;
		to /= MathF.Sqrt( squared );
		float facing = Vector3.Dot( to, normal );
		if ( facing <= 0 ) return default;
		float cone = -Vector3.Dot( to, lamp.Forward );
		if ( cone <= lamp.CosOuter ) return default;
		float inside = lamp.CosInner > lamp.CosOuter ? Math.Clamp( (cone - lamp.CosOuter) / (lamp.CosInner - lamp.CosOuter), 0, 1 ) : 1;
		return lamp.Color * (Math.Clamp( 1 / (lamp.Quadratic * squared) - lamp.Truncation, 0, 1 ) * inside * facing);
	}
}
