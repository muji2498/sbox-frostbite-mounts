using System;
using System.Collections.Generic;
using System.Linq;

namespace FrostbiteMounts;

/// <summary>
/// A door that opens while a player stands in one of its boxes. Every machine works it out from where the players are, so
/// nothing is sent.
/// </summary>
public sealed class FrostbiteAutomaticDoor : Component
{
	public sealed class Box
	{
		/// <summary>Its middle and how it's turned, from the door's.</summary>
		public Transform Place { get; set; }

		/// <summary>How far it goes either way along each of its axes.</summary>
		public Vector3 HalfSize { get; set; }

		/// <summary>The team (1 or 2) it opens the door for, 0 for anyone.</summary>
		public int Team { get; set; }
	}

	[Property] public List<Box> Boxes { get; set; } = new();

	[Property] public List<FrostbiteMover> Leaves { get; set; } = new();

	/// <summary>
	/// Seconds the way open takes.
	/// </summary>
	[Property] public float Length { get; set; } = 1;

	/// <summary>
	/// Seconds it stays open once nobody stands in its box.
	/// </summary>
	[Property] public float CloseDelay { get; set; }

	/// <summary>
	/// Whether it plays through, opening and closing, each time someone steps up, as a gate that lets one through does.
	/// </summary>
	[Property] public bool Cycles { get; set; }

	[Property] public string OpenSound { get; set; }
	[Property] public string CloseSound { get; set; }

	// How far above a player's feet their middle is.
	const float PlayerMiddle = 36;

	float _at;
	bool _opening, _playing;
	TimeSince _occupied = 1000;

	// Sounds load in the background: asked for here, they're in by the time someone gets to the door.
	protected override void OnStart()
	{
		foreach ( var path in new[] { OpenSound, CloseSound } )
			if ( !string.IsNullOrEmpty( path ) ) _ = SoundFile.Load( path )?.LoadAsync();
	}

	protected override void OnUpdate()
	{
		bool inside = Scene.GetAllComponents<PlayerController>().Any( p => Boxes.Any( b => Opens( b, p.GameObject ) ) );
		if ( inside ) _occupied = 0;
		if ( Cycles ) Cycle( inside );
		else Follow( inside || _opening && _occupied < CloseDelay );
	}

	// With no game mode to say who is on which team, a team's door is anyone's.
	bool Opens( Box box, GameObject player )
	{
		var local = WorldTransform.ToWorld( box.Place ).PointToLocal( player.WorldPosition + Vector3.Up * PlayerMiddle );
		if ( MathF.Abs( local.x ) > box.HalfSize.x || MathF.Abs( local.y ) > box.HalfSize.y || MathF.Abs( local.z ) > box.HalfSize.z ) return false;
		return box.Team == 0 || FrostbiteCapturePoint.TeamOf is not { } teamOf || teamOf( player ) == box.Team;
	}

	void Follow( bool open )
	{
		if ( open != _opening )
		{
			_opening = open;
			Play( open ? OpenSound : CloseSound );
		}
		MoveTo( Math.Clamp( _at + (open ? Time.Delta : -Time.Delta), 0, Length ) );
	}

	void Cycle( bool inside )
	{
		if ( !_playing )
		{
			if ( !inside ) return;
			_playing = true;
			_at = 0;
			Play( OpenSound );
		}
		MoveTo( MathF.Min( _at + Time.Delta, Length ) );
		if ( _at < Length ) return;
		_playing = false;
		Play( CloseSound );
	}

	void MoveTo( float at )
	{
		if ( at == _at ) return;
		_at = at;
		foreach ( var leaf in Leaves ) if ( leaf.IsValid() ) leaf.HeldAt = at;
	}

	void Play( string path )
	{
		if ( string.IsNullOrEmpty( path ) || SoundFile.Load( path ) is not { } file ) return;
		var handle = Sound.PlayFile( file, 1, 1, 0, 0 );
		if ( handle.IsValid() ) { handle.Position = WorldPosition; handle.Distance = 3000; }
	}
}
