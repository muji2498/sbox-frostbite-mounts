using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Levels;

/// <summary>
/// Where a player opens a door from (Extents: half its size), and the team that can, 0 for any.
/// </summary>
public sealed record LevelDoorBox( Matrix World, Vector3 Extents, int Team = 0 );

/// <summary>
/// A door that opens while a player stands in one of its boxes. Its leaves are the movers whose
/// Automatic is its index, and their only clip is the way open. It closes CloseDelay seconds after the last one leaves; one
/// that Cycles plays its clip through each time instead, opening and closing. Where SoundEvents, its sounds are what their
/// assets play on "Open" and "Close". A door on something that moves goes with that Mover.
/// </summary>
public sealed record LevelAutomaticDoor( IReadOnlyList<LevelDoorBox> Boxes, float CloseDelay = 0, bool Cycles = false, string OpenSound = null, string CloseSound = null,
	bool SoundEvents = false, int Mover = -1 );

/// <summary>
/// A prefab that works doors: placed beside a door's leaves, it's linked to them and to the box players open it from, and given
/// how far each leaf slides and along which of its axes. A team's doors open from that team's own box, and a one way door from
/// either team's, each on its side. The fields, links and events are ids in its interface.
/// </summary>
public sealed record DoorController( string[] Blueprints, int LeftLeaf, int RightLeaf, int LeftDistance, int RightDistance, int AlongX, int AlongY, int AlongZ,
	int Team, int OneWay, int Team1Box, int Team2Box, int Opening, int Closing );

/// <summary>
/// Doors that open by themselves for a player: wired up by a trigger and sequences in their own prefab, or worked by a controller.
/// </summary>
public sealed partial class LevelReader
{
	public List<LevelAutomaticDoor> AutomaticDoors { get; } = new();

	// The automatic door each leaf belongs to, for the instance being read.
	readonly Dictionary<EbxObject, int> _automaticLeaves = new( ReferenceEqualityComparer.Instance );

	static readonly int GeometryLink = FieldHash( "Geometry" ), PlayersInside = FieldHash( "NumPlayersInside" ), InputA = FieldHash( "A" ),
		EnterEvent = FieldHash( "OnEnter" ), LeaveEvent = FieldHash( "OnLeave" ), PauseEvent = FieldHash( "Pause" ),
		SlideTime = FieldHash( "DoorSlideTime" ), StartOpen = FieldHash( "StartOpen" ), EnableRight = FieldHash( "EnableRight" ), EnableLeft = FieldHash( "EnableLeft" );

	// The controller's own slide time.
	const float DefaultSlideTime = 1.5f;

	void ReadAutomaticDoors( EbxObject world, Matrix parent )
	{
		// Instances of a prefab share its objects: what the last one made of them goes.
		foreach ( var o in world.GetArray( "Objects" ).Select( Deref ) )
			if ( o is not null && _automaticLeaves.Remove( o ) && _sequenced.TryGetValue( o, out var d ) && d.Clips.Any( c => c.Role == LevelClip.Opening ) ) _sequenced.Remove( o );
		ReadControlledDoors( world, parent );
		ReadTriggeredDoors( world, parent );
	}

	(Matrix World, Vector3 Extents)? LinkedBox( EbxObject world, EbxObject source, Matrix parent, int? link = null ) =>
		world.GetArray( "LinkConnections" ).Select( Deref )
			.Where( c => c is not null && ReferenceEquals( Deref( c["Source"] ), source ) && ToInt( c["SourceFieldId"] ) == (link ?? GeometryLink) )
			.Select( c => Deref( c["Target"] ) ).FirstOrDefault( t => t?.Type == "OBBData" ) is { } obb ? Box( obb, parent ) : null;

	void ReadControlledDoors( EbxObject world, Matrix parent )
	{
		if ( _db.Conventions.DoorController is not { } controller ) return;
		List<EbxObject> properties = null, events = null;
		foreach ( var o in world.GetArray( "Objects" ).Select( Deref ) )
		{
			if ( o?["Blueprint"] is not EbxPointer { External: { } x } || _db.ResolveFileGuid( x.FileGuid, "" ) is not { } blueprint
				|| !controller.Blueprints.Contains( blueprint, StringComparer.OrdinalIgnoreCase ) || LinkedBox( world, o, parent ) is not { } box ) continue;

			properties ??= world.GetArray( "PropertyConnections" ).Select( Deref ).Where( c => c is not null ).ToList();
			var iface = Deref( world["Interface"] );
			// What the prefab's interface, or a constant beside it, gives the controller.
			string Given( int field ) => Feed( properties, o, field ) is not { } feed ? null
				: ReferenceEquals( Deref( feed["Source"] ), iface ) ? _fieldValues.GetValueOrDefault( ToInt( feed["SourceFieldId"] ) )
				: BoolAt( properties, iface, feed["Source"], ToInt( feed["SourceFieldId"] ), 0 )?.ToString();
			// Values are written with their type before them ("Float32 2.75").
			bool? Flag( int field ) => bool.TryParse( Given( field )?.Split( ' ' )[^1], out var b ) ? b : null;
			float? Amount( int field ) => float.TryParse( Given( field )?.Split( ' ' )[^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var f ) ? f : null;

			if ( Flag( EnabledField ) == false || Flag( StartOpen ) == true ) { Count( $"door not worked by players: {blueprint}" ); continue; }
			int axis = Flag( controller.AlongZ ) == true ? 2 : Flag( controller.AlongY ) == true ? 1 : 0;
			float time = Amount( SlideTime ) is > 0 and var given ? given : DefaultSlideTime;
			bool any = false;
			foreach ( var (output, distance, enable) in new[] { (controller.LeftLeaf, controller.LeftDistance, EnableLeft), (controller.RightLeaf, controller.RightDistance, EnableRight) } )
			{
				if ( Flag( enable ) == false || Amount( distance ) is not { } far || far == 0 ) continue;
				foreach ( var c in properties.Where( c => ReferenceEquals( Deref( c["Source"] ), o ) && ToInt( c["SourceFieldId"] ) == output ) )
				{
					if ( Deref( c["Target"] ) is not { } leaf || ToInt( c["TargetFieldId"] ) is not (BlueprintTransformField or TransformField) ) continue;
					var parts = Enumerable.Range( 0, 6 ).Select( p => p == axis ? new[] { (0f, 0f), (time, far) } : new[] { (0f, 0f) } ).ToArray();
					AddLeaf( leaf, new LevelClip( false, false, time, parts, Matrix.Identity, PlacementOf( leaf ) ) );
					any = true;
				}
			}
			if ( !any ) continue;

			LevelDoorBox TeamBox( int link, int team ) => LinkedBox( world, o, parent, link ) is { } own ? new( own.World, own.Extents, team ) : new( box.World, box.Extents, team );
			int team = TeamIn( Given( controller.Team ) );
			var boxes = new List<LevelDoorBox>();
			if ( team == 0 ) boxes.Add( new( box.World, box.Extents ) );
			if ( team == 1 || Flag( controller.OneWay ) == true ) boxes.Add( TeamBox( controller.Team1Box, 1 ) );
			if ( team == 2 || Flag( controller.OneWay ) == true ) boxes.Add( TeamBox( controller.Team2Box, 2 ) );
			events ??= world.GetArray( "EventConnections" ).Select( Deref ).Where( c => c is not null ).ToList();
			AutomaticDoors.Add( new LevelAutomaticDoor( boxes, OpenSound: DoorSound( events, o, controller.Opening, OpenEvent ),
				CloseSound: DoorSound( events, o, controller.Closing, CloseEvent ), SoundEvents: true, Mover: _mover ) );
		}
	}

	static readonly int OpenEvent = FieldHash( "Open" ), CloseEvent = FieldHash( "Close" );

	// "TeamId Team1", or the number on its own.
	static int TeamIn( string value ) => value is { Length: > 0 } && value[^1] is '1' or '2' ? value[^1] - '0' : 0;

	// The sound a controller's event plays by sending it another: a door's sound is one asset that answers to both.
	string DoorSound( List<EbxObject> events, EbxObject controller, int sent, int played ) =>
		events.Where( c => ReferenceEquals( Deref( c["Source"] ), controller ) && EventId( c, "SourceEvent" ) == sent && EventId( c, "TargetEvent" ) == played )
			.Select( c => Deref( c["Target"] ) ).Where( t => t?.Type == "DiceSoundEntityData" )
			.Select( t => SoundName( t ) ?? (t["DefaultSound"] is EbxPointer { External: { } x } ? _db.ResolveFileGuid( x.FileGuid, "" ) : null) ).FirstOrDefault( s => s is not null );

	// A leaf of the next door to be added.
	void AddLeaf( EbxObject leaf, LevelClip open )
	{
		_sequenced[leaf] = (new List<LevelClip> { open with { Role = LevelClip.Opening } }, false);
		_automaticLeaves[leaf] = AutomaticDoors.Count;
	}

	void ReadTriggeredDoors( EbxObject world, Matrix parent )
	{
		var triggers = world.GetArray( "Objects" ).Select( Deref ).Where( o => o?.Type == "GeometryTriggerEntityData" && o.Get( "Enabled", true ) ).ToList();
		if ( triggers.Count == 0 ) return;
		var events = world.GetArray( "EventConnections" ).Select( Deref ).Where( c => c is not null ).ToList();
		var properties = world.GetArray( "PropertyConnections" ).Select( Deref ).Where( c => c is not null ).ToList();
		var leaves = world.GetArray( "Objects" ).Select( Deref ).Where( o => o is not null && IsDoorLeaf( o ) )
			.Select( o => (Leaf: o, Clips: LeafClips( properties, o )) ).Where( l => l.Clips.Count > 0 ).ToList();
		if ( leaves.Count == 0 ) return;

		foreach ( var trigger in triggers )
		{
			if ( LinkedBox( world, trigger, parent ) is not { } box ) continue;
			var (enter, leave) = (Reached( events, trigger, EnterEvent ), Reached( events, trigger, LeaveEvent ));
			foreach ( var compare in CountedBy( properties, trigger ) )
			{
				int than = ToInt( compare["B"] );
				enter.AddRange( Reached( events, compare, Comparing( 1, than ) ) );
				leave.AddRange( Reached( events, compare, Comparing( 0, than ) ) );
			}

			var opening = enter.Where( r => r.Event == StartEvent ).Select( r => r.Sequence ).ToHashSet( ReferenceEqualityComparer.Instance );
			var closing = leave.Where( r => r.Event == StartEvent ).ToList();
			bool any = false;
			EbxObject first = null;
			float opened = 0;
			foreach ( var (leaf, clips) in leaves )
			{
				var clip = clips.FirstOrDefault( c => _ownSequence.TryGetValue( c, out var s ) && opening.Contains( s ) );
				if ( clip is null ) continue;
				var sequence = _ownSequence[clip];
				// One sequence that opens, waits to be started again and closes is open where it's paused.
				var pause = enter.Where( r => r.Event == PauseEvent && ReferenceEquals( r.Sequence, sequence ) ).Select( r => (float?)r.Delay ).FirstOrDefault();
				if ( pause is { } at && at < clip.Length ) clip = clip with { Length = at };
				AddLeaf( leaf, clip );
				first ??= sequence;
				opened = clip.Length;
				any = true;
			}
			if ( !any ) continue;

			var sounds = SoundsOf( events, first );
			bool cycles = closing.Count == 0;
			var closer = closing.Select( r => r.Sequence ).FirstOrDefault( s => !ReferenceEquals( s, first ) );
			AutomaticDoors.Add( new LevelAutomaticDoor( new[] { new LevelDoorBox( box.World, box.Extents ) }, cycles ? 0 : closing.Min( r => r.Delay ), cycles,
				sounds.Where( s => s.Time < opened ).Select( s => s.Sound ).FirstOrDefault(),
				cycles ? sounds.Skip( 1 ).Select( s => s.Sound ).LastOrDefault() : closer is null ? sounds.Where( s => s.Time >= opened ).Select( s => s.Sound ).FirstOrDefault() : SoundsOf( events, closer ).Select( s => s.Sound ).FirstOrDefault(), Mover: _mover ) );
		}
	}

	// What moves a leaf. A sequence wired to its BlueprintTransform places it; one wired to its Transform moves it from where
	// it's placed, along its own axes, so the two leaves of a door, turned to face each other, can share one.
	List<LevelClip> LeafClips( List<EbxObject> properties, EbxObject leaf )
	{
		if ( _sequenced.TryGetValue( leaf, out var placed ) ) return placed.Clips;
		var clips = new List<LevelClip>();
		foreach ( var c in Into( properties, leaf, TransformField ) )
			Clips( properties, Deref( c["Source"] ), ToInt( c["SourceFieldId"] ), 0, Matrix.Identity, PlacementOf( leaf ), false, clips, partial: true );
		return clips;
	}

	// Triggers move other things too: a camera that looks round, an alarm's light.
	bool IsDoorLeaf( EbxObject reference ) => reference["Blueprint"] is EbxPointer { External: { } x } && _db.ResolveFileGuid( x.FileGuid, "" ) is { } name
		&& name[(name.LastIndexOf( '/' ) + 1)..].Contains( "door", StringComparison.OrdinalIgnoreCase );

	// The sequences an event reaches, through splitters and delays, with the event each gets and how long after.
	static List<(EbxObject Sequence, int Event, float Delay)> Reached( List<EbxObject> events, EbxObject source, int? sent )
	{
		var reached = new List<(EbxObject, int, float)>();
		void Follow( EbxObject from, int? ev, float delay, int depth )
		{
			if ( depth > 8 ) return;
			foreach ( var c in events )
			{
				if ( !ReferenceEquals( Deref( c["Source"] ), from ) || ev is { } only && EventId( c, "SourceEvent" ) != only || Deref( c["Target"] ) is not { } target ) continue;
				switch ( target.Type )
				{
					case "SequenceEntityData" or "SyncedSequenceEntityData": reached.Add( (target, EventId( c, "TargetEvent" ), delay) ); break;
					case "EventSplitterEntityData": Follow( target, null, delay, depth + 1 ); break;
					case "DelayEntityData": Follow( target, null, delay + target.Get( "Delay", 0f ), depth + 1 ); break;
				}
			}
		}
		if ( sent is not null ) Follow( source, sent, 0, 0 );
		return reached;
	}

	// The comparisons a trigger's count of players goes into.
	static IEnumerable<EbxObject> CountedBy( List<EbxObject> properties, EbxObject trigger )
	{
		foreach ( var c in properties.Where( c => ReferenceEquals( Deref( c["Source"] ), trigger ) && ToInt( c["SourceFieldId"] ) == PlayersInside ) )
		{
			if ( Deref( c["Target"] ) is not { } to ) continue;
			var ends = to.Type is "SyncedIntEntityData" or "IntEntityData" ? properties.Where( p => ReferenceEquals( Deref( p["Source"] ), to ) ) : new[] { c };
			foreach ( var end in ends )
				if ( ToInt( end["TargetFieldId"] ) == InputA && Deref( end["Target"] ) is { Type: "CompareIntEntityData" } compare ) yield return compare;
		}
	}

	// Whichever of a comparison's events says what it finds without a "not" in it.
	static int Comparing( int a, int b ) => FieldHash( a == b ? b == 0 ? "A=B" : "A>=B" : a > b ? "A>B" : "A<B" );

	// The sounds a sequence starts, and when.
	List<(string Sound, float Time)> SoundsOf( List<EbxObject> events, EbxObject sequence )
	{
		var times = sequence.GetArray( "Events" ).Select( Deref ).Where( e => e is not null ).GroupBy( e => EventId( e, "Event" ) ).ToDictionary( g => g.Key, g => ToInt( g.First()["Time"] ) / 1000f );
		return events.Where( c => ReferenceEquals( Deref( c["Source"] ), sequence ) && EventId( c, "TargetEvent" ) == StartEvent && Deref( c["Target"] )?.Type == "SoundEntityData" )
			.Select( c => (Sound: SoundName( Deref( c["Target"] ) ), Time: times.GetValueOrDefault( EventId( c, "SourceEvent" ) )) )
			.Where( s => s.Sound is not null ).OrderBy( s => s.Time ).ToList();
	}
}
