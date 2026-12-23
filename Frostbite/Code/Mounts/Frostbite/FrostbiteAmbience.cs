using System;
using System.Collections.Generic;
using System.Linq;

namespace FrostbiteMounts;

[Title( "Frostbite Sound Area" ), Category( "Frostbite" ), Icon( "surround_sound" )]
public sealed class FrostbiteSoundArea : Component
{
	[Property] public string Sound { get; set; }
	[Property] public float Volume { get; set; } = 1;
	[Property] public List<Vector3> Points { get; set; } = new();
	[Property] public List<int> Starts { get; set; } = new();
	[Property] public List<float> Heights { get; set; } = new();

	// How well the area fits a listener at p: null if no outline holds it from above, else how far it is outside that outline's reach, and the outline's size.
	public (float Vertical, float Size)? Fit( Vector3 p )
	{
		(float, float)? best = null;
		for ( int s = 0; s < Starts.Count; s++ )
		{
			int start = Starts[s], end = s + 1 < Starts.Count ? Starts[s + 1] : Points.Count;
			if ( end - start < 3 || !Inside( p, start, end ) ) continue;
			float floor = Points[start].z, top = floor + Heights[s];
			float vertical = p.z < floor ? floor - p.z : p.z > top ? p.z - top : 0;
			var fit = (vertical, Size( start, end ));
			if ( best is null || fit.CompareTo( best.Value ) < 0 ) best = fit;
		}
		return best;
	}

	bool Inside( Vector3 p, int start, int end )
	{
		bool inside = false;
		for ( int i = start, j = end - 1; i < end; j = i++ )
		{
			var a = Points[i]; var b = Points[j];
			if ( (a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x ) inside = !inside;
		}
		return inside;
	}

	float Size( int start, int end )
	{
		float area = 0;
		for ( int i = start, j = end - 1; i < end; j = i++ ) area += (Points[j].x + Points[i].x) * (Points[j].y - Points[i].y);
		return MathF.Abs( area ) / 2;
	}
}

/// <summary>
/// Plays the ambience of the area the camera is in.
/// </summary>
[Title( "Frostbite Ambience" ), Category( "Frostbite" ), Icon( "graphic_eq" )]
public sealed class FrostbiteAmbience : Component
{
	const float Crossfade = 1.5f;

	FrostbiteSoundArea _playing, _candidate;
	SoundHandle _handle;
	TimeSince _candidateSince;

	protected override void OnUpdate()
	{
		if ( Scene.Camera is not { } camera ) return;
		var p = camera.WorldPosition;

		FrostbiteSoundArea best = null;
		(float, float) bestFit = default;
		foreach ( var area in GetComponentsInChildren<FrostbiteSoundArea>() )
			if ( area.Fit( p ) is { } fit && (best is null || fit.CompareTo( bestFit ) < 0) ) { best = area; bestFit = fit; }

		// A short wait before switching, so walking along an edge doesn't flip back and forth.
		if ( best != _candidate ) { _candidate = best; _candidateSince = 0; }
		if ( best != _playing && _candidateSince > 0.3f ) Play( best );
		if ( _handle.IsValid() && _playing.IsValid() ) _handle.Volume = _playing.Volume;
	}

	void Play( FrostbiteSoundArea area )
	{
		if ( _handle.IsValid() ) _handle.Stop( Crossfade );
		_handle = default;
		_playing = area;
		if ( area is null || string.IsNullOrEmpty( area.Sound ) || SoundFile.Load( area.Sound ) is not { } file ) return;
		_handle = Sound.PlayFile( file, area.Volume, 1, 0, Crossfade );
		if ( _handle.IsValid() ) _handle.SpacialBlend = 0;
	}

	protected override void OnDisabled()
	{
		if ( _handle.IsValid() ) _handle.Stop( 0.5f );
		_handle = default;
		_playing = _candidate = null;
	}
}

/// <summary>
/// A sound a level plays where it stands.
/// </summary>
[Title( "Frostbite Spot Sound" ), Category( "Frostbite" ), Icon( "spatial_audio" )]
public sealed class FrostbiteSpotSound : Component
{
	[Property] public string Sound { get; set; }
	[Property] public float Volume { get; set; } = 1;

	/// <summary>
	/// How far it carries, in units.
	/// </summary>
	[Property] public float Range { get; set; } = 1200;

	SoundHandle _handle;

	protected override void OnUpdate()
	{
		if ( Scene.Camera is not { } camera ) return;
		float distance = camera.WorldPosition.Distance( WorldPosition );
		if ( distance < Range && !_handle.IsValid() && !string.IsNullOrEmpty( Sound ) && SoundFile.Load( Sound ) is { } file )
		{
			_handle = Sandbox.Sound.PlayFile( file, Volume, 1, 0, 0.5f );
			if ( _handle.IsValid() ) { _handle.Position = WorldPosition; _handle.Distance = Range; }
		}
		else if ( distance > Range * 1.2f && _handle.IsValid() )
		{
			_handle.Stop( 0.5f );
			_handle = default;
		}
	}

	protected override void OnDisabled()
	{
		if ( _handle.IsValid() ) _handle.Stop( 0.2f );
		_handle = default;
	}
}
