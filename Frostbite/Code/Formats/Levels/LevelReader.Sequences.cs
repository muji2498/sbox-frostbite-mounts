using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Levels;


public sealed record LevelClip( bool AutoStart, bool Looping, float Length, IReadOnlyList<(float Time, float Value)[]> Parts, Matrix Before, Matrix After, bool OpenBefore = false, string Role = null,
	int Timeline = -1 )
{
	/// <summary>The Role of an automatic door's way open, which the door says how far along is.</summary>
	public const string Opening = "opening";

	// The placement at a time, eased between keys; the keys' own tangents are flat at the ends.
	public Matrix Pose( float time )
	{
		if ( Looping && Length > 0 ) time %= Length;
		var p = new float[6];
		for ( int i = 0; i < 6; i++ ) p[i] = Sample( Parts[i], time, Looping );
		return Before * Matrix.CreateRotationX( p[3] ) * Matrix.CreateRotationY( p[4] ) * Matrix.CreateRotationZ( p[5] )
			* Matrix.CreateTranslation( new Vector3( p[0], p[1], p[2] ) ) * After;
	}

	// Where the part is as the level starts: a looping clip's start, a starting one's end, an automatic door closed.
	public Matrix StartPose => Pose( Looping || Role == Opening ? 0 : Length );

	static float Sample( (float Time, float Value)[] keys, float time, bool linear )
	{
		if ( keys.Length == 0 ) return 0;
		if ( time <= keys[0].Time ) return keys[0].Value;
		for ( int i = 1; i < keys.Length; i++ )
		{
			if ( time > keys[i].Time ) continue;
			var (t0, v0) = keys[i - 1];
			var (t1, v1) = keys[i];
			float x = t1 > t0 ? (time - t0) / (t1 - t0) : 1;
			// A loop keeps its speed through its keys, a one-off eases between them.
			return v0 + (v1 - v0) * (linear ? x : x * x * (3 - 2 * x));
		}
		return keys[^1].Value;
	}
}

// On: the mover it's carried by.
public sealed record LevelMover( Matrix Parent, Matrix Start, IReadOnlyList<LevelClip> Clips, bool Shootable, string EngineSound = null, int Door = -1, string Name = null, int Automatic = -1, int On = -1 );

/// <summary>
/// Parts a prefab's sequences move.
/// </summary>
public sealed partial class LevelReader
{
	// The field id of ReferenceObjectData.BlueprintTransform in a PropertyConnection.
	const int BlueprintTransformField = -409930682;

	const int SpawnTransformField = 2085022312;

	// An entity's own Transform: a light's, say.
	const int TransformField = -2024647575;

	// TransformMultiplierEntityData's and TransformHubEntityData's fields.
	const int In1Field = 193450867, In2Field = 193450864, OutField = 193453899;

	public List<LevelMover> Movers { get; } = new();

	readonly Dictionary<EbxObject, (List<LevelClip> Clips, bool Shootable)> _sequenced = new( ReferenceEqualityComparer.Instance );
	readonly Dictionary<ulong, byte[]> _trackKeys = new();
	int _mover = -1;

	void ReadStartPoses( EbxObject world )
	{
		ReadLinkedPoses( world );
		var connections = world.GetArray( "PropertyConnections" ).Select( Deref ).Where( c => c is not null ).ToList();
		bool shootable = world.GetArray( "LinkConnections" ).Concat( world.GetArray( "EventConnections" ) ).Select( Deref )
			.Any( c => Deref( c?["Source"] )?.Type == "UnderFireTriggerEntityData" );
		foreach ( var c in connections )
		{
			if ( Deref( c["Target"] ) is not { } target || !Places( ToInt( c["TargetFieldId"] ), target ) ) continue;
			var clips = new List<LevelClip>();
			Clips( connections, Deref( c["Source"] ), ToInt( c["SourceFieldId"] ), 0, Matrix.Identity, Matrix.Identity, false, clips );
			if ( clips.Count > 0 ) _sequenced[target] = (clips, shootable);
		}
	}

	static bool Places( int field, EbxObject target ) => field is BlueprintTransformField or SpawnTransformField || field == TransformField && IsLight( target );

	static bool IsLight( EbxObject o ) => o?.Type is "PointLightEntityData" or "SpotLightEntityData" || IsLamp( o );

	(List<LevelClip> Clips, bool Shootable)? DrivenBy( EbxObject reference, Guid file )
	{
		if ( _sequenced.TryGetValue( reference, out var d ) ) return d;
		if ( reference.InstanceGuid != Guid.Empty && _linked.TryGetValue( (file, reference.InstanceGuid), out var clips ) ) return (clips, false);
		return null;
	}

	Matrix PlacementOf( EbxObject reference, Guid file = default ) =>
		DrivenBy( reference, file ) is { } d && d.Clips.FirstOrDefault( c => c.AutoStart || c.Looping || c.Role == LevelClip.Opening ) is { } start ? start.StartPose
		: _placedBy.TryGetValue( reference, out var placed ) ? placed
		: IsLight( reference ) ? reference.GetObject( "Transform" ) is { } own ? ToMatrix( own ) : Matrix.Identity : Transform( reference );

	void ReadDriven( EbxObject reference, Guid file, Matrix parent, Action<Matrix> read )
	{
		// Only a door's leaves move on something that moves itself.
		int automatic = _automaticLeaves.GetValueOrDefault( reference, -1 ), on = _mover;
		if ( DrivenBy( reference, file ) is not { } d || on >= 0 && automatic < 0 ) { read( PlacementOf( reference, file ) * parent ); return; }
		var start = PlacementOf( reference, file );
		bool linked = !_sequenced.ContainsKey( reference );
		var name = linked && reference["Blueprint"] is EbxPointer { External: { } bp } ? _db.ResolveFileGuid( bp.FileGuid, "" ) : null;
		var clips = linked ? d.Clips : d.Clips.Select( c => OwnTimeline( c, reference ) ).ToList();
		Movers.Add( new LevelMover( parent, start, clips, d.Shootable, Door: _door, Name: name, Automatic: automatic, On: on ) );
		_mover = Movers.Count - 1;
		try { read( start * parent ); }
		finally { _mover = on; }
	}

	readonly Dictionary<LevelClip, EbxObject> _ownSequence = new( ReferenceEqualityComparer.Instance );

	// Tied to its sequence's timeline when the level's logic plays that sequence, else as it is.
	LevelClip OwnTimeline( LevelClip clip, EbxObject reference )
	{
		if ( clip.Looping || clip.Timeline >= 0 || !_ownSequence.TryGetValue( clip, out var sequence ) ) return clip;
		var world = _path[..Math.Max( 0, _path.Length - IdOf( reference ).Length - 1 )];
		var key = $"{world}/{IdOf( sequence )}";
		// Either the timeline switches things too, or logic beside it starts it (a lift's doors, say). One started only through
		// the prefab's interface is its own: a piece's destruction sets it off (an awning collapsing once it's shot).
		if ( !_timelineByKey.TryGetValue( key, out var timeline ) || !Switches.Any( s => s.Timeline == timeline ) && (clip.AutoStart || !StartedBeside( sequence )) ) return clip;
		return clip with { Timeline = timeline };
	}

	bool StartedBeside( EbxObject sequence )
	{
		var iface = Deref( _currentWorld?["Interface"] );
		return _currentWorld?.GetArray( "EventConnections" ).Select( Deref ).Any( c => c is not null && ReferenceEquals( Deref( c["Target"] ), sequence )
			&& EventId( c, "TargetEvent" ) == StartEvent && Deref( c["Source"] ) is { } source && !ReferenceEquals( source, iface ) ) == true;
	}

	readonly Dictionary<(Guid File, Guid Instance), List<LevelClip>> _linked = new();
	readonly Dictionary<LevelClip, (object Sequence, string Path)> _clipSequence = new( ReferenceEqualityComparer.Instance );

	void ReadLinkedPoses( EbxObject world )
	{
		var connections = world.GetArray( "PropertyConnections" ).Select( Deref ).Where( c => c is not null ).ToList();
		foreach ( var c in connections )
		{
			int field = ToInt( c["TargetFieldId"] );
			if ( field is not (BlueprintTransformField or TransformField) || c["Target"] is not EbxPointer { External: { } target } || field == TransformField && !IsLight( Find( c["Target"] ) ) ) continue;
			var clips = new List<LevelClip>();
			LinkedClips( connections, c["Source"], ToInt( c["SourceFieldId"] ), 0, clips );
			if ( clips.Count > 0 ) _linked[(target.FileGuid, target.ClassGuid)] = clips;
		}
	}

	EbxObject Find( object value ) => Deref( value )
		?? (value is EbxPointer { External: { } x } ? Resolve( value )?.Objects.FirstOrDefault( o => o.InstanceGuid == x.ClassGuid ) : null);

	static bool Same( object a, object b ) =>
		a is EbxPointer { External: { } x } ? b is EbxPointer { External: { } y } && x == y : Deref( a ) is { } o && ReferenceEquals( o, Deref( b ) );

	void LinkedClips( List<EbxObject> connections, object end, int field, int depth, List<LevelClip> clips )
	{
		if ( depth > 6 || Find( end ) is not { } source ) return;
		switch ( source.Type )
		{
			case "SequenceEntityData":
			case "SyncedSequenceEntityData":
				if ( ReadClip( source, field, Matrix.Identity, Matrix.Identity ) is { } clip )
				{
					clips.Add( clip );
					_clipSequence[clip] = (end, _path);
				}
				return;

			case "TransformHubEntityData":
			case "TransformSelectorEntityData":
				// In1 first: what a selector gives until it's flipped.
				foreach ( var c in connections.Where( c => Same( c["Target"], end ) ).OrderBy( c => ToInt( c["TargetFieldId"] ) == In1Field ? 0 : 1 ) )
					LinkedClips( connections, c["Source"], ToInt( c["SourceFieldId"] ), depth + 1, clips );
				return;
		}
	}

	void LinkMoverTimelines()
	{
		for ( int i = 0; i < Movers.Count; i++ )
		{
			var mover = Movers[i];
			if ( !mover.Clips.Any( _clipSequence.ContainsKey ) ) continue;
			var clips = mover.Clips.Select( clip =>
			{
				if ( !_clipSequence.TryGetValue( clip, out var s ) || clip.Looping || Locate( s.Sequence, s.Path ) is not { } found ) return clip;
				int timeline = TimelineOf( found.Object, found.Path );
				if ( mover.Name is { } name ) Timelines[timeline] = Timelines[timeline] with { Name = name };
				return clip with { Timeline = timeline };
			} ).ToList();
			Movers[i] = mover with { Clips = clips };
		}
	}

	// What reaches the output is before * the source's output * after. Partial takes sequences that key only some of its parts.
	void Clips( List<EbxObject> connections, EbxObject source, int field, int depth, Matrix before, Matrix after, bool open, List<LevelClip> clips, bool partial = false )
	{
		if ( source is null || depth > 6 ) return;
		switch ( source.Type )
		{
			case "SequenceEntityData":
			case "SyncedSequenceEntityData":
				if ( ReadClip( source, field, before, after, partial ) is { } clip )
				{
					var (role, initial) = _roles.GetValueOrDefault( source );
					var added = clip with { OpenBefore = open, Role = role, AutoStart = clip.AutoStart || initial };
					// A sequence whose time is fed in through ExternalTime follows gameplay state, not the clock: it holds its first frame.
					if ( Into( connections, source, ExternalTimeField ).Any() ) added = added with { AutoStart = true, Looping = false, Length = 0 };
					clips.Add( added );
					_ownSequence[added] = source;
				}
				return;

			case "TransformHubEntityData":
			case "TransformSelectorEntityData": // a door's leaf: whichever of its sequences played last
				foreach ( var c in Into( connections, source, null ) )
					Clips( connections, Deref( c["Source"] ), ToInt( c["SourceFieldId"] ), depth + 1, before, after, open, clips, partial );
				return;

			case "TransformMultiplierEntityData":
				// Out = In1 * In2
				int count = clips.Count;
				foreach ( var c in Into( connections, source, In1Field ) )
					Clips( connections, Deref( c["Source"] ), ToInt( c["SourceFieldId"] ), depth + 1, before, Input( connections, source, In2Field, depth ) * after, open, clips );
				if ( clips.Count > count ) return;
				bool fromInterface = Into( connections, source, In1Field ).Any( c => Deref( c["Source"] )?.Type == "InterfaceDescriptorData" );
				foreach ( var c in Into( connections, source, In2Field ) )
					Clips( connections, Deref( c["Source"] ), ToInt( c["SourceFieldId"] ), depth + 1, before * Input( connections, source, In1Field, depth ), after, open || fromInterface, clips );
				return;
		}
	}

	static IEnumerable<EbxObject> Into( List<EbxObject> connections, EbxObject target, int? field ) =>
		connections.Where( c => ReferenceEquals( Deref( c["Target"] ), target ) && (field is null || ToInt( c["TargetFieldId"] ) == field) );

	Matrix Input( List<EbxObject> connections, EbxObject entity, int field, int depth )
	{
		if ( Into( connections, entity, field ).FirstOrDefault() is { } c ) return Output( connections, Deref( c["Source"] ), depth + 1 );
		return entity.GetObject( field == In1Field ? "In1" : "In2" ) is { } lt ? ToMatrix( lt ) : Matrix.Identity;
	}

	// A prefab's interface fields are set per instance, and taken as no change.
	Matrix Output( List<EbxObject> connections, EbxObject source, int depth )
	{
		if ( source is null || depth > 8 ) return Matrix.Identity;
		return source.Type switch
		{
			"LocatorEntityData" => source.GetObject( "Transform" ) is { } lt ? ToMatrix( lt ) : Matrix.Identity,
			"TransformMultiplierEntityData" => Input( connections, source, In1Field, depth ) * Input( connections, source, In2Field, depth ),
			_ => Matrix.Identity,
		};
	}

	// A sequence's transform output; null unless all six parts are keyed, or with partial any is, the rest staying as they are.
	LevelClip ReadClip( EbxObject sequence, int field, Matrix before, Matrix after, bool partial = false )
	{
		var parts = new (float, float)[6][];
		foreach ( var track in sequence.GetArray( "PropertyTracks" ).Select( Deref ) )
		{
			if ( track?.Type != "TransformPartPropertyTrackData" || ToInt( track["Id"] ) != field ) continue;
			int part = ToInt( track["TransformPart"] ), start = ToInt( track["KeyStartIndex"] ), count = ToInt( track["KeyCount"] );
			if ( part is < 0 or > 5 || count <= 0 || track["Resource"] is not ulong rid ) continue;
			if ( !_trackKeys.TryGetValue( rid, out var keys ) )
				_trackKeys[rid] = keys = _db.ResByRid.TryGetValue( rid, out var res ) ? _db.GetResData( res ) : Array.Empty<byte>();
			if ( (start + count) * 24 > keys.Length ) continue;

			var list = new (float, float)[count];
			for ( int k = 0; k < count; k++ )
				list[k] = (BitConverter.ToSingle( keys, (start + k) * 24 ), BitConverter.ToSingle( keys, (start + k) * 24 + 4 ));
			parts[part] = list;
		}
		if ( partial ? parts.All( p => p is null ) : parts.Any( p => p is null ) ) return null;
		for ( int i = 0; i < 6; i++ ) parts[i] ??= new[] { (0f, 0f) };
		float length = parts.Max( p => p[^1].Item1 );
		return new LevelClip( sequence.Get( "AutoStart", false ), sequence.Get( "Looping", false ), length, parts, before, after );
	}
}
