using System;
using System.Text.RegularExpressions;
using Frostbite;
using Frostbite.Ant;
using Frostbite.Resources;
using FbPose = Frostbite.Ant.BonePose;

namespace FrostbiteMounts.Bf4;

sealed partial class ViewModelLoader
{
	static readonly HashSet<string> EmptyVariants = new( StringComparer.OrdinalIgnoreCase )
		{ "IdlePose", "SprintPose", "ZoomPose", "ZoomIn", "ZoomOut", "ZoomFire", "Fire", "Deploy" };

	// A launcher's round is a bone of the gun, parked out of sight while the tube is empty.
	FbPose[] ParkedWhenEmpty( AntRig rig, List<AntClip> clips, FbPose[] baseLocal )
	{
		var reload = clips.FirstOrDefault( c => c.Name.Equals( "ReloadClipEmpty", StringComparison.OrdinalIgnoreCase ) )
			?? clips.FirstOrDefault( c => c.Name.Equals( "ReloadEmpty", StringComparison.OrdinalIgnoreCase ) );
		if ( reload is null || reload.Additive ) return null;

		var local = baseLocal.ToArray();
		rig.ApplyLocal( reload, 0, local );
		FbPose[] parked = null;
		foreach ( var ch in reload.Channels )
		{
			if ( ch.Positions is not { Length: > 0 } || !ch.Name.StartsWith( "Wep_", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( !rig.Index.TryGetValue( ch.Name, out int b ) ) continue;
			if ( Vector3.DistanceBetween( local[b].Position, baseLocal[b].Position ) < 1 ) continue;
			parked ??= new FbPose[baseLocal.Length];
			parked[b] = local[b];
			Log.Trace( $"BF4: {info.Id} hides {ch.Name} while empty" );
		}
		return parked;
	}

	// The level's animation graph picks each gun's hip fire clips by its weapon class and identity.
	void AddGameFire( AntBank bank, FirstPersonRig fp, List<AntClip> clips, FbPose[] baseLocal )
	{
		var lib = fp.Animations;
		var weapon = lib.WeaponAssetFor( bank );
		if ( weapon is null ) return;

		AntClip fire = null;
		foreach ( var controller in lib.FireControllers( weapon ) )
		{
			var anim = lib.AnimationFor( controller, bank );
			AntClip clip = null;
			try { if ( anim is not null ) clip = lib.Decode( anim, controller ); }
			catch ( Exception e ) { Log.Trace( $"BF4: {info.Id} fire clip {controller.Name}: {e.Message}" ); }
			if ( clip is null || clip.Channels.Count == 0 ) continue;

			fire = clip.Additive ? AntClip.Layered( "Fire", null, clip, ShotFrames( fp.Rig, clip, baseLocal ) + 1 ) : clip;
			fire.Name = "Fire";
			Log.Trace( $"BF4: {info.Id} ({weapon.Name}) fires with {controller.Name}{(clip.Additive ? $", {fire.FrameCount - 1} frames a shot" : "")}" );
			break;
		}
		if ( fire is null ) return;

		clips.RemoveAll( c => c.Name.Equals( "Fire", StringComparison.OrdinalIgnoreCase ) );
		clips.Add( fire );
	}

	// The gun's SprintPose with the graph's additive sprint loops laid over it.
	void AddGameSprint( AntBank bank, FirstPersonRig fp, List<AntClip> clips )
	{
		var lib = fp.Animations;
		int index = clips.FindIndex( c => c.Name.Equals( "SprintPose", StringComparison.OrdinalIgnoreCase ) );
		if ( index < 0 || clips[index].Additive || lib.WeaponAssetFor( bank ) is not { } weapon ) return;

		var loops = new List<AntClip>();
		foreach ( var controller in lib.SprintControllers( weapon ) )
		{
			var anim = lib.AnimationFor( controller, bank );
			try
			{
				if ( anim is not null && lib.Decode( anim, controller ) is { Additive: true, Channels.Count: > 0, FrameCount: > 1 } loop ) loops.Add( loop );
			}
			catch ( Exception e ) { Log.Trace( $"BF4: {info.Id} sprint clip {controller.Name}: {e.Message}" ); }
		}
		if ( loops.Count == 0 ) return;

		// Stack the loops: each carries the next as its overlay.
		var stack = loops[^1];
		for ( int i = loops.Count - 2; i >= 0; i-- ) stack = AntClip.Layered( loops[i].Name, loops[i], stack, stack.FrameCount );

		// One stride: the shortest loop; the longer ones ride along for that long.
		int frames = loops.Min( l => l.FrameCount );
		var sprint = AntClip.Layered( "SprintPose", clips[index], stack, frames );
		sprint.Fps = stack.Fps;
		clips[index] = sprint;
		Log.Trace( $"BF4: {info.Id} sprints with {string.Join( " + ", loops.Select( l => l.Name ) )}, {frames} frames" );
	}

	// The soldier's own hints that cover can be peeked from: additive twists of the arms and gun, played in over the idle pose
	// (the frames' base) and then held. "PeekHint{side}" plays in, "PeekHint{side}Pose" holds its last frame. The controller's
	// keys are every other tick: it plays them at its FPSScale.
	static readonly (string Controller, string Side)[] PeekHints =
		{ ("Crouch_PeekHintLeft", "Left"), ("Crouch_PeekHintRight", "Right"), ("Crouch_PeekHintOver", "Over") };

	void AddGamePeekHints( FirstPersonRig fp, List<AntClip> clips, AntClip idle )
	{
		if ( idle is null || idle.Additive ) return;
		var lib = fp.Animations;
		foreach ( var (name, side) in PeekHints )
		{
			var controller = lib.Named( name );
			AntClip hint = null;
			try { if ( lib.AnimationFor( controller, null ) is { } anim ) hint = lib.Decode( anim, controller ); }
			catch ( Exception e ) { Log.Trace( $"BF4: {info.Id} peek hint {name}: {e.Message}" ); }
			if ( hint is not { Additive: true, Channels.Count: > 0 } ) continue;

			var playIn = AntClip.Layered( $"PeekHint{side}", null, hint, hint.FrameCount );
			playIn.Fps = hint.Fps * Math.Clamp( controller.Get( "FPSScale", 1f ), 0.1f, 1 );
			clips.Add( playIn );
			clips.Add( AntClip.Layered( $"PeekHint{side}Pose", null, LastFrame( hint ), 1 ) );
		}
	}

	static AntClip LastFrame( AntClip clip )
	{
		var last = new AntClip { Name = clip.Name, Fps = clip.Fps, Additive = clip.Additive, KeyTimes = new[] { 0 } };
		foreach ( var ch in clip.Channels )
			last.Channels.Add( new AntChannel
			{
				Name = ch.Name,
				Kind = ch.Kind,
				Rotations = ch.Rotations is { Length: > 0 } r ? new[] { r[^1] } : ch.Rotations,
				Positions = ch.Positions is { Length: > 0 } p ? new[] { p[^1] } : ch.Positions,
			} );
		return last;
	}

	void AddGameZoom( FirstPersonRig fp, List<AntClip> clips, FbPose[] baseLocal )
	{
		AntClip Find( string name ) => clips.FirstOrDefault( c => c.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) );
		bool IsZoom( AntClip c ) => c.Name.StartsWith( "zoom", StringComparison.OrdinalIgnoreCase );

		var zoom = Find( "ZoomPose" );
		var rig = fp.Rig;
		if ( zoom is null || zoom.Additive || !rig.Index.TryGetValue( "Wep_Root", out int root ) || !rig.Index.TryGetValue( "CameraJoint", out int cam ) )
		{
			clips.RemoveAll( IsZoom );
			return;
		}

		Vector3 GunAt( AntClip clip, int frame )
		{
			var local = baseLocal.ToArray();
			if ( clip is not null ) rig.ApplyLocal( clip, frame, local );
			var model = rig.ToModel( local );
			return model[cam].Inverse().Then( model[root] ).ToTransform().Translation;
		}

		var result = new List<AntClip> { zoom };

		AntClip Transition( string source, string name, Vector3 target )
		{
			var clip = Find( source );
			if ( clip is null || clip.Additive || clip.FrameCount < 2 ) return null;
			int end = clip.FrameCount;
			for ( int f = 1; f < clip.FrameCount; f++ )
				if ( Vector3.DistanceBetween( GunAt( clip, f ), target ) < 0.003f ) { end = f + 1; break; }
			clip.Name = name;
			_frameLimit[name] = end;
			return clip;
		}
		var zoomIn = Transition( "zoomInOut", "ZoomIn", GunAt( zoom, 0 ) );
		var zoomOut = Transition( "ZoomOut", "ZoomOut", GunAt( null, 0 ) );
		if ( zoomIn is not null ) result.Add( zoomIn );
		if ( zoomOut is not null ) result.Add( zoomOut );

		AntClip zoomFire = null;
		var fire = Find( "Fire" );
		if ( Find( "zoomFire" ) is { Additive: false } own ) zoomFire = own;
		else if ( fire is { Channels.Count: 0, Overlay: { } loop } ) zoomFire = AntClip.Layered( "ZoomFire", zoom, loop, fire.OverlayFrames );
		else if ( fire is { Additive: true } ) zoomFire = AntClip.Layered( "ZoomFire", zoom, fire, fire.FrameCount );
		else if ( fire is not null ) zoomFire = AntClip.Layered( "ZoomFire", zoom, ChangeFrom( rig, fire, baseLocal ), fire.FrameCount );
		if ( zoomFire is not null )
		{
			zoomFire.Name = "ZoomFire";
			zoomFire.Fps = zoomFire.Overlay?.Fps ?? zoomFire.Fps;
			result.Add( zoomFire );
		}

		if ( Find( "ZoomBoltAction" ) is { Additive: false } bolt ) result.Add( bolt );

		clips.RemoveAll( c => IsZoom( c ) || result.Contains( c ) );
		clips.AddRange( result.Where( c => ZoomClips.Contains( c.Name ) ) );
		Log.Trace( $"BF4: {info.Id} aims with {string.Join( ", ", result.Select( c => $"{c.Name}({(_frameLimit.TryGetValue( c.Name, out var n ) ? n : c.FrameCount)}fr)" ) )}" );
	}

	// Each frame's change from baseLocal: rotations multiply in, positions add.
	static AntClip ChangeFrom( AntRig rig, AntClip clip, FbPose[] baseLocal )
	{
		var delta = new AntClip { Name = clip.Name, Fps = clip.Fps, Additive = true, KeyTimes = clip.KeyTimes };
		foreach ( var ch in clip.Channels )
		{
			if ( !rig.Index.TryGetValue( ch.Name, out int b ) ) continue;
			var from = baseLocal[b];
			delta.Channels.Add( new AntChannel
			{
				Name = ch.Name,
				Kind = ch.Kind,
				Rotations = ch.Rotations?.Select( r => (from.Rotation.Inverse * r).Normal ).ToArray(),
				Positions = ch.Positions?.Select( p => p - from.Position ).ToArray(),
			} );
		}
		return delta;
	}

	// Where the loop works the gun's parts, the first frame they're back home; otherwise from the rate of fire.
	int ShotFrames( AntRig rig, AntClip loop, FbPose[] baseLocal )
	{
		int byRate = Math.Clamp( (int)MathF.Round( loop.Fps * 60f / MathF.Max( info.RoundsPerMinute, 60 ) ), 2, 12 );
		if ( !rig.Index.TryGetValue( "Wep_Root", out int root ) ) return byRate;
		var parts = Enumerable.Range( 0, rig.Skeleton.BoneCount )
			.Where( b => b != root && rig.Skeleton.BoneNames[b].StartsWith( "Wep_", StringComparison.OrdinalIgnoreCase ) ).ToArray();

		float Moved( int frame, Vector3[] home )
		{
			var local = baseLocal.ToArray();
			rig.ApplyLocal( loop, frame, local );
			var model = rig.ToModel( local );
			var inv = model[root].Inverse();
			float most = 0;
			for ( int i = 0; i < parts.Length; i++ )
			{
				var p = inv.Then( model[parts[i]] ).ToTransform().Translation;
				if ( home is null ) continue;
				most = MathF.Max( most, Vector3.DistanceBetween( p, home[i] ) );
			}
			return most;
		}
		Vector3[] Home()
		{
			var local = baseLocal.ToArray();
			rig.ApplyLocal( loop, 0, local );
			var model = rig.ToModel( local );
			var inv = model[root].Inverse();
			return parts.Select( b => inv.Then( model[b] ).ToTransform().Translation ).ToArray();
		}

		var home = Home();
		bool away = false;
		for ( int f = 1; f <= Math.Min( 12, loop.FrameCount - 1 ); f++ )
		{
			float d = Moved( f, home );
			if ( d > 0.005f ) away = true;
			else if ( away && d < 0.001f ) return f;
		}
		return byRate;
	}
}
