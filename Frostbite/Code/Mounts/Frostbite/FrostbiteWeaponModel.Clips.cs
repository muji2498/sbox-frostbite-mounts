using System;

namespace FrostbiteMounts;

public sealed partial class FrostbiteWeaponModel
{
	void PlayClipSound( string clip )
	{
		if ( _clipSounds is null )
		{
			_clipSounds = new Dictionary<string, SoundEvent>( StringComparer.OrdinalIgnoreCase );
			foreach ( var entry in ClipSounds ?? new() )
				if ( entry.Split( '=', 2 ) is [var name, var path] && FrostbiteWeaponSounds.Event( path ) is { } e )
					_clipSounds[name] = e;
		}

		StopClipSound();
		if ( _clipSounds.TryGetValue( clip, out var sound ) ) _clipSound = GameObject.PlaySound( sound, Vector3.Zero );
	}

	void StopClipSound()
	{
		if ( _clipSound is not null && _clipSound.IsValid() ) _clipSound.Stop( 0.05f );
		_clipSound = null;
	}

	void CaptureRest()
	{
		if ( _hasRest || !Pivot.IsValid() ) return;
		_rest = Pivot.LocalTransform;
		_hasRest = true;
	}

	// The renderer's clips can only be read or played while it has a model in the scene: switching weapons quickly can
	// catch it between taking its model down and putting it back up.
	bool ClipsReady => Renderer.IsValid() && Renderer.Model is not null && Renderer.SceneObject.IsValid();

	bool HasClip( string name )
	{
		if ( !UseClips || !ClipsReady ) return false;
		_clips ??= new HashSet<string>( Renderer.Sequence.SequenceNames ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase );
		return _clips.Contains( name );
	}

	string FirstClip( params string[] names ) => names.FirstOrDefault( HasClip );

	// Starts a clip from the top; duration stretches it to fit the weapon's timing.
	void Play( string name, float duration = 0, bool loop = false, bool blend = true )
	{
		if ( name is null || !HasClip( name ) ) return;
		var seq = Renderer.Sequence;
		seq.Blending = blend;
		seq.Name = name;
		seq.Looping = loop;
		seq.Time = 0;
		seq.PlaybackRate = duration > 0.05f && seq.Duration > 0 ? seq.Duration / duration : 1;
		_playing = name;
		_playingLoops = loop;
		if ( !loop && Animate ) PlayClipSound( name );
	}

	void ReturnToIdle()
	{
		_queued = null;
		var rest = RestClip();
		if ( HasClip( rest ) ) Play( rest, loop: true );
	}

	string RestClip() => Loaded( IsAiming && HasClip( Aim ) ? Aim : IsSprinting() && HasClip( Sprint ) ? Sprint : HintPose() ?? Idle );

	// Not straight after a shot: the gun comes up to fire.
	string HintPose() => PeekHint != PeekSide.None && _sinceAttack > 0.5f && HasClip( $"PeekHint{PeekHint}Pose" ) ? $"PeekHint{PeekHint}Pose" : null;

	PeekSide _shownHint;

	// A hint coming on plays in from the rest pose; one going off blends back to it.
	void UpdatePeekHint()
	{
		if ( PeekHint == _shownHint ) return;
		_shownHint = PeekHint;
		if ( _playingLoops && !_reloading && HintPose() is { } pose && RestClip() == pose && HasClip( $"PeekHint{PeekHint}" ) )
			Play( $"PeekHint{PeekHint}" );
	}

	// An empty launcher plays the "Empty" twin, which keeps the round parked out of sight.
	string Loaded( string clip ) => clip is not null && IsEmpty && HasClip( "Empty" + clip ) ? "Empty" + clip : clip;

	void UpdateClips()
	{
		if ( !Renderer.IsValid() ) return;

		Renderer.Attributes.Set( "FrostbiteReticle", IsAiming && _aimBlend > 0.8f ? 1f : 0f );
		if ( Renderer.SceneObject is { } scene ) scene.RenderingEnabled = !ScopeView;

		if ( !UseClips ) return;

		// A model put back up starts over, so the rest clip is played again once it's there.
		if ( !ClipsReady )
		{
			_playing = null;
			_queued = null;
			return;
		}

		UpdatePeekHint();
		if ( _playing is null ) ReturnToIdle();
		else if ( _queued is { } next && (Renderer.Sequence.IsFinished || Renderer.Sequence.TimeNormalized >= 0.5f) )
		{
			_queued = null;
			Play( next, CycleDuration );
		}
		else if ( !_playingLoops && Renderer.Sequence.IsFinished ) ReturnToIdle();
		else if ( _playingLoops && !_reloading && RestClip() is var rest && rest != _playing && HasClip( rest ) )
			Play( rest, loop: true );

		if ( string.IsNullOrEmpty( FollowBone ) || !Renderer.TryGetBoneTransform( FollowBone, out var bone ) ) return;
		if ( MuzzleGameObject.IsValid() ) MuzzleGameObject.WorldPosition = bone.PointToWorld( MuzzleOffset );
		if ( MuzzleGameObject.IsValid() ) MuzzleGameObject.WorldRotation = bone.Rotation;
		if ( ShellEjectGameObject.IsValid() )
		{
			ShellEjectGameObject.WorldPosition = bone.PointToWorld( EjectOffset );
			ShellEjectGameObject.WorldRotation = bone.Rotation * Rotation.FromYaw( -90 );
		}
	}
}
