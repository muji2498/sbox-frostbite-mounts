using System.Collections.Generic;
using System.Linq;
using Frostbite.Levels;

namespace FrostbiteMounts;

/// <summary>
/// A door players open and close.
/// </summary>
public sealed class FrostbiteDoor : Component
{
	/// <summary>
	/// Names the door the same on every player's machine.
	/// </summary>
	[Property] public string Key { get; set; }

	[Property] public bool Open { get; set; }

	[Property] public List<FrostbiteMover> Leaves { get; set; } = new();
	[Property] public string OpenSound { get; set; }
	[Property] public string CloseSound { get; set; }
	[Property] public string Sound { get; set; }

	/// <summary>
	/// Seconds between uses.
	/// </summary>
	[Property] public float Cooldown { get; set; } = 1.5f;

	TimeSince _used = 100;

	internal bool CanUse => _used > Cooldown;

	static FrostbiteDoor Find( string key ) => Game.ActiveScene?.GetAllComponents<FrostbiteDoor>().FirstOrDefault( d => d.Key == key );

	internal void Use()
	{
		if ( Key is not null && CanUse ) RequestToggle( Key );
	}

	[Rpc.Host]
	static void RequestToggle( string key )
	{
		if ( Find( key ) is { CanUse: true } door ) BroadcastSet( key, !door.Open );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void BroadcastSet( string key, bool open ) => Find( key )?.Set( open );

	void Set( bool open )
	{
		_used = 0;
		Open = open;
		foreach ( var leaf in Leaves.Where( l => l.IsValid() ) ) leaf.PlayRole( open ? "open" : "close" );
		Play( open ? OpenSound : CloseSound );
		Play( Sound );
	}

	void Play( string path )
	{
		if ( string.IsNullOrEmpty( path ) || SoundFile.Load( path ) is not { } file ) return;
		var handle = Sandbox.Sound.PlayFile( file, 1, 1, 0, 0 );
		if ( handle.IsValid() ) { handle.Position = WorldPosition; handle.Distance = 3000; }
	}
}

public sealed class FrostbiteDoorHandle : Component, Component.IPressable
{
	[Property] public FrostbiteDoor Door { get; set; }

	bool IPressable.CanPress( IPressable.Event e ) => Door.IsValid() && Door.CanUse;

	bool IPressable.Press( IPressable.Event e )
	{
		Door?.Use();
		return true;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) =>
		Door.IsValid() ? new IPressable.Tooltip( Door.Open ? "Close" : "Open", "door_front", null ) : null;
}
