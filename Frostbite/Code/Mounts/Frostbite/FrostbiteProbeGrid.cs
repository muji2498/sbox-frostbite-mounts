using System;

namespace FrostbiteMounts;

/// <summary>
/// A box of light probes, held here and drawn through an <see cref="IndirectLightVolume"/>: the light reaching each from
/// all round, and how far it sees, so it doesn't light what's behind a wall.
/// </summary>
sealed class FrostbiteProbeGrid
{
	const int LightTexels = FrostbiteProbeRays.LightTile * FrostbiteProbeRays.LightTile;
	const int DistanceTexels = FrostbiteProbeRays.DistanceTile * FrostbiteProbeRays.DistanceTile;

	// Updates a probe averages over. The first ones weigh in fully, then it keeps following what changes.
	const int Settled = 24;

	// The box's own units between probes, which its scale brings to their spacing.
	const float Unit = 1024;

	// Bytes a texel of light and of distance takes.
	const int LightBytes = 8, DistanceBytes = 4;

	// Times the light is uploaded for each time the distances are: in a level that stands still they hardly change.
	const int LightPerDistance = 8;

	public readonly int X, Y, Z;
	public readonly Vector3 Spacing;
	public int Count => X * Y * Z;

	/// <summary>The first probe's place, in whole probes from the world's origin.</summary>
	public Vector3Int Origin { get; private set; }

	/// <summary>How often each probe has looked round since it came in.</summary>
	public readonly int[] Updates;

	// What each probe knows, kept where its place in the world wraps round to, so a box that moves keeps it in place.
	readonly Vector3[] _light;
	// The mean distance and mean squared distance, as shares of the furthest that matters to the probe.
	readonly Vector2[] _distance;
	readonly Vector3[] _offset;
	// Both as the textures hold them.
	readonly byte[] _lightTexels, _distanceTexels;
	readonly float _diagonal;

	readonly GameObject _object;
	readonly IndirectLightVolume _volume;
	readonly Texture _lightTexture, _distanceTexture, _offsetTexture;
	readonly byte[] _lightStaging, _distanceStaging, _offsetStaging;
	int _nextLayer, _uploads;

	public FrostbiteProbeGrid( GameObject parent, string name, Vector3Int counts, Vector3 spacing, Vector3Int origin, float blend )
	{
		(X, Y, Z) = (counts.x, counts.y, counts.z);
		Spacing = spacing;
		Origin = origin;
		_diagonal = spacing.Length;
		Updates = new int[Count];
		_light = new Vector3[Count * LightTexels];
		_distance = new Vector2[Count * DistanceTexels];
		_offset = new Vector3[Count];
		_lightTexels = new byte[Count * LightTexels * LightBytes];
		_distanceTexels = new byte[Count * DistanceTexels * DistanceBytes];
		_lightStaging = new byte[_lightTexels.Length];
		_distanceStaging = new byte[_distanceTexels.Length];
		_offsetStaging = new byte[Count * 16];
		_lightTexture = Texture.CreateVolume( X * FrostbiteProbeRays.LightTile, Y * FrostbiteProbeRays.LightTile, Z, ImageFormat.RGBA16161616F ).Finish();
		_distanceTexture = Texture.CreateVolume( X * FrostbiteProbeRays.DistanceTile, Y * FrostbiteProbeRays.DistanceTile, Z, ImageFormat.RG1616F ).Finish();
		_offsetTexture = Texture.CreateVolume( X, Y, Z, ImageFormat.RGBA32323232F ).Finish();

		_object = new GameObject( parent, true, name );
		_object.Flags |= GameObjectFlags.NotSaved;
		_object.WorldScale = spacing / Unit;
		_volume = _object.Components.Create<IndirectLightVolume>( false );
		_volume.ProbeDensity = 1;
		_volume.Bounds = new BBox( 0, new Vector3( X - 1, Y - 1, Z - 1 ) * Unit );
		_volume.BakeVersion = 1;
		_volume.NormalBias = MathF.Min( spacing.x, spacing.z ) * 0.15f;
		_volume.ViewBias = MathF.Min( spacing.x, spacing.z ) * 0.1f;
		_volume.BlendDistance = blend;
		_volume.IrradianceTexture = _lightTexture;
		_volume.DistanceTexture = _distanceTexture;
		_volume.RelocationTexture = _offsetTexture;
		Place();
	}

	/// <summary>Whether the engine lays its probes out as they are here.</summary>
	public bool Fits => _volume.ProbeCounts == new Vector3Int( X, Y, Z );

	/// <summary>Whether it's drawn with.</summary>
	public bool Shown => _volume.Enabled;

	public void Show() => _volume.Enabled = true;

	public void Dispose()
	{
		if ( _object.IsValid() ) _object.Destroy();
		_lightTexture?.Dispose();
		_distanceTexture?.Dispose();
		_offsetTexture?.Dispose();
	}

	void Place()
	{
		_object.WorldPosition = new Vector3( Origin.x * Spacing.x, Origin.y * Spacing.y, Origin.z * Spacing.z );
		// The engine takes a volume in again when a property changes, not when it moves; a tint's alpha does nothing.
		_volume.RuntimeTint = Color.White.WithAlpha( _volume.RuntimeTint.a == 1 ? 0.5f : 1 );
	}

	static int Wrap( int at, int size ) => (at % size + size) % size;

	// The probe at a place in the box.
	int Index( int x, int y, int z ) => (Wrap( Origin.z + z, Z ) * Y + Wrap( Origin.y + y, Y )) * X + Wrap( Origin.x + x, X );

	// A probe's place in the box.
	Vector3Int PlaceOf( int probe ) => new( Wrap( probe % X - Origin.x, X ), Wrap( probe / X % Y - Origin.y, Y ), Wrap( probe / (X * Y) - Origin.z, Z ) );

	public Vector3 GridPosition( int probe )
	{
		var at = Origin + PlaceOf( probe );
		return new Vector3( at.x * Spacing.x, at.y * Spacing.y, at.z * Spacing.z );
	}

	public Vector3 Offset( int probe ) => _offset[probe];

	/// <summary>Moves a probe off its place, out of a wall say.</summary>
	public void Move( int probe, Vector3 offset ) => _offset[probe] = offset;

	float Furthest( int probe ) => MathF.Max( 1, _diagonal + _offset[probe].Length );

	/// <summary>Blends in what a probe's rays brought back.</summary>
	public void Put( int probe, FrostbiteProbeRays rays, Vector3[] radiance, float[] distance )
	{
		int updates = Updates[probe];
		float share = 1f / Math.Min( updates + 1, Settled );
		for ( int t = 0; t < LightTexels; t++ )
		{
			var sum = Vector3.Zero;
			for ( int r = 0, w = t * FrostbiteProbeRays.Count; r < FrostbiteProbeRays.Count; r++, w++ ) sum += radiance[r] * rays.Light[w];
			ref var at = ref _light[probe * LightTexels + t];
			at += (sum - at) * share;
		}
		float furthest = Furthest( probe );
		for ( int t = 0; t < DistanceTexels; t++ )
		{
			float mean = 0, square = 0;
			for ( int i = rays.First[t]; i < rays.First[t + 1]; i++ )
			{
				float d = MathF.Min( distance[rays.Ray[i]] / furthest, 1 );
				mean += d * rays.Weight[i];
				square += d * d * rays.Weight[i];
			}
			ref var at = ref _distance[probe * DistanceTexels + t];
			at += (new Vector2( mean, square ) - at) * share;
		}
		Updates[probe] = updates + 1;
		Store( probe );
	}

	// Writes a probe out as the textures hold it.
	void Store( int probe )
	{
		for ( int t = probe * LightTexels; t < (probe + 1) * LightTexels; t++ )
		{
			var v = _light[t];
			PutHalf( _lightTexels, t * LightBytes, v.x );
			PutHalf( _lightTexels, t * LightBytes + 2, v.y );
			PutHalf( _lightTexels, t * LightBytes + 4, v.z );
			PutHalf( _lightTexels, t * LightBytes + 6, 1 );
		}
		for ( int t = probe * DistanceTexels; t < (probe + 1) * DistanceTexels; t++ )
		{
			var v = _distance[t];
			PutHalf( _distanceTexels, t * DistanceBytes, v.x );
			PutHalf( _distanceTexels, t * DistanceBytes + 2, MathF.Sqrt( MathF.Max( v.y - v.x * v.x, 0 ) ) );
		}
	}

	/// <summary>
	/// Stands in for probes that have seen nothing: lit as the other grid's probe that best sees their place, and as short
	/// sighted as if they stood in a wall, so any other probe near what's being lit counts for more.
	/// </summary>
	public void Guess( FrostbiteProbeGrid from )
	{
		for ( int probe = 0; probe < Count; probe++ )
		{
			if ( Updates[probe] > 0 ) continue;
			int best = from.Nearest( GridPosition( probe ) );
			if ( best >= 0 ) Array.Copy( from._light, best * LightTexels, _light, probe * LightTexels, LightTexels );
			else Array.Clear( _light, probe * LightTexels, LightTexels );
			Array.Fill( _distance, new Vector2( 0.15f, 0.0325f ), probe * DistanceTexels, DistanceTexels );
			_offset[probe] = default;
			Store( probe );
		}
	}

	// The probe that counts for most at point, or -1 where none has looked round.
	int Nearest( Vector3 point )
	{
		int best = -1;
		float most = 0;
		var cell = CellOf( point, out var part );
		for ( int i = 0; i < 8; i++ )
		{
			int probe = Corner( cell, part, i, out float weight );
			if ( Updates[probe] == 0 ) continue;
			var to = GridPosition( probe ) + _offset[probe] - point;
			float length = to.Length;
			weight = (weight + 1e-3f) * (length < 1e-3f ? 1 : Seen( probe, to / length, length ) + 1e-6f);
			if ( weight > most ) (best, most) = (probe, weight);
		}
		return best;
	}

	// The cell of eight probes a point is in, and how far across it.
	Vector3Int CellOf( Vector3 point, out Vector3 part )
	{
		float x = Math.Clamp( point.x / Spacing.x - Origin.x, 0, X - 1 ), y = Math.Clamp( point.y / Spacing.y - Origin.y, 0, Y - 1 ), z = Math.Clamp( point.z / Spacing.z - Origin.z, 0, Z - 1 );
		var cell = new Vector3Int( Math.Min( (int)x, X - 2 ), Math.Min( (int)y, Y - 2 ), Math.Min( (int)z, Z - 2 ) );
		part = new Vector3( x - cell.x, y - cell.y, z - cell.z );
		return cell;
	}

	// One of a cell's eight probes, and its share of a point that far across the cell.
	int Corner( Vector3Int cell, Vector3 part, int corner, out float weight )
	{
		int x = corner & 1, y = corner >> 1 & 1, z = corner >> 2;
		weight = (x == 1 ? part.x : 1 - part.x) * (y == 1 ? part.y : 1 - part.y) * (z == 1 ? part.z : 1 - part.z);
		return Index( cell.x + x, cell.y + y, cell.z + z );
	}

	// How far a probe that's length away along to sees the point it's looked at from.
	float Seen( int probe, Vector3 to, float length )
	{
		var seen = _distance[probe * DistanceTexels + FrostbiteProbeRays.TexelOf( -to, FrostbiteProbeRays.DistanceTile )];
		float beyond = length / Furthest( probe ) - seen.x * 1.01f;
		if ( beyond <= 0 ) return 1;
		float variance = MathF.Max( seen.y - seen.x * seen.x, 1e-4f );
		float chance = variance / (variance + beyond * beyond);
		return chance * chance * chance;
	}

	public bool Covers( Vector3 point )
	{
		float x = point.x / Spacing.x - Origin.x, y = point.y / Spacing.y - Origin.y, z = point.z / Spacing.z - Origin.z;
		return x >= 0 && y >= 0 && z >= 0 && x <= X - 1 && y <= Y - 1 && z <= Z - 1;
	}

	/// <summary>The light reaching a surface at point, from the probes round it that see it. Null where none does.</summary>
	public Vector3? Sample( Vector3 point, Vector3 normal )
	{
		int lightTexel = FrostbiteProbeRays.TexelOf( normal, FrostbiteProbeRays.LightTile );
		var sum = Vector3.Zero;
		float total = 0;
		var cell = CellOf( point, out var part );
		for ( int i = 0; i < 8; i++ )
		{
			int probe = Corner( cell, part, i, out float weight );
			if ( Updates[probe] == 0 ) continue;
			var to = GridPosition( probe ) + _offset[probe] - point;
			float length = to.Length;
			if ( length < 1e-3f ) continue;
			to /= length;
			// A probe beside or a little behind the surface still says something of the light there.
			weight *= MathF.Max( Vector3.Dot( to, normal ), 0.05f );
			if ( weight <= 1e-5f ) continue;
			weight *= Seen( probe, to, length );
			sum += _light[probe * LightTexels + lightTexel] * weight;
			total += weight;
		}
		return total > 1e-7f ? sum / total : null;
	}

	/// <summary>Moves the box to start at origin. The probes still in it keep what they know, and the rest start over.</summary>
	public void Shift( Vector3Int origin )
	{
		var by = origin - Origin;
		for ( int probe = 0; probe < Count; probe++ )
		{
			var at = PlaceOf( probe ) - by;
			if ( at.x >= 0 && at.y >= 0 && at.z >= 0 && at.x < X && at.y < Y && at.z < Z ) continue;
			Updates[probe] = 0;
			_offset[probe] = default;
		}
		Origin = origin;
	}

	/// <summary>Uploads everything and moves the drawn box to where the probes are.</summary>
	public void UploadAll()
	{
		for ( int z = 0; z < Z; z++ ) Lay( z );
		(_nextLayer, _uploads) = (0, 0);
		UploadLight();
		UploadDistance();
		Place();
	}

	/// <summary>Lays out the next layer of probes, and uploads them all once each has been.</summary>
	public void UploadNext()
	{
		Lay( _nextLayer );
		if ( ++_nextLayer < Z ) return;
		_nextLayer = 0;
		if ( ++_uploads % LightPerDistance == 0 ) UploadDistance();
		else UploadLight();
	}

	// The engine takes a volume's texels only all at once.
	void UploadLight() => _lightTexture.Update3D( _lightStaging, 0, 0, 0, X * FrostbiteProbeRays.LightTile, Y * FrostbiteProbeRays.LightTile, Z );

	void UploadDistance()
	{
		_distanceTexture.Update3D( _distanceStaging, 0, 0, 0, X * FrostbiteProbeRays.DistanceTile, Y * FrostbiteProbeRays.DistanceTile, Z );
		_offsetTexture.Update3D( _offsetStaging, 0, 0, 0, X, Y, Z );
	}

	// Lays a layer's probes out as the textures hold them.
	void Lay( int z )
	{
		const int lightTile = FrostbiteProbeRays.LightTile, distanceTile = FrostbiteProbeRays.DistanceTile;
		for ( int y = 0; y < Y; y++ )
			for ( int x = 0; x < X; x++ )
			{
				int probe = Index( x, y, z );
				Rows( _lightTexels, probe, _lightStaging, x, y, z, lightTile, LightBytes );
				Rows( _distanceTexels, probe, _distanceStaging, x, y, z, distanceTile, DistanceBytes );
				int at = ((z * Y + y) * X + x) * 16;
				BitConverter.TryWriteBytes( _offsetStaging.AsSpan( at ), _offset[probe].x );
				BitConverter.TryWriteBytes( _offsetStaging.AsSpan( at + 4 ), _offset[probe].y );
				BitConverter.TryWriteBytes( _offsetStaging.AsSpan( at + 8 ), _offset[probe].z );
				BitConverter.TryWriteBytes( _offsetStaging.AsSpan( at + 12 ), 1f );
			}
	}

	// Lays a probe's tile into its place in the texture.
	void Rows( byte[] tiles, int probe, byte[] texels, int x, int y, int z, int tile, int bytes )
	{
		int row = tile * bytes;
		for ( int r = 0; r < tile; r++ )
			Buffer.BlockCopy( tiles, (probe * tile + r) * row, texels, (((z * Y + y) * tile + r) * X + x) * row, row );
	}

	static void PutHalf( byte[] to, int at, float value ) => BitConverter.TryWriteBytes( to.AsSpan( at ), (Half)MathF.Min( value, 65000 ) );
}
