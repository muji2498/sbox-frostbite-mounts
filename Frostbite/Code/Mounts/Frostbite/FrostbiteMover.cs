using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Levels;

namespace FrostbiteMounts;

/// <summary>
/// A part of a level its prefab's sequences move.
/// </summary>
public sealed class FrostbiteMover : Component, Component.IDamageable
{
	public sealed class Channel
	{
		public List<Vector2> Keys { get; set; } = new();
	}

	public sealed class Clip
	{
		public bool AutoStart { get; set; }
		public bool Looping { get; set; }
		public bool OpenBefore { get; set; }
		public string Role { get; set; }
		public int Timeline { get; set; } = -1;
		public float Length { get; set; }
		// The fixed transforms either side of the tracks (row major, Frostbite's frame).
		public List<float> Before { get; set; } = new();
		public List<float> After { get; set; } = new();
		// Translation x, y, z then rotation about x, y, z in degrees, in Frostbite's frame.
		public List<Channel> Parts { get; set; } = new();

		public static Clip From( LevelClip clip ) => new()
		{
			AutoStart = clip.AutoStart,
			Looping = clip.Looping,
			OpenBefore = clip.OpenBefore,
			Role = clip.Role,
			Timeline = clip.Timeline,
			Length = clip.Length,
			Parts = clip.Parts.Select( p => new Channel { Keys = p.Select( k => new Vector2( k.Time, k.Value ) ).ToList() } ).ToList(),
			Before = Floats( clip.Before ),
			After = Floats( clip.After ),
		};

		static List<float> Floats( Matrix m ) => new() { m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44 };
		static Matrix ToMatrix( List<float> f ) => f is { Count: 16 }
			? new( f[0], f[1], f[2], f[3], f[4], f[5], f[6], f[7], f[8], f[9], f[10], f[11], f[12], f[13], f[14], f[15] ) : Matrix.Identity;

		LevelClip _clip;
		public LevelClip Level( float orbitRadius, float orbitBank )
		{
			if ( _clip is not null ) return _clip;
			var before = ToMatrix( Before );
			// Out from the middle of the turn (to its left, so it flies forward) and banked into it.
			if ( OpenBefore )
				before = Matrix.CreateRotationZ( -orbitBank ) * Matrix.CreateTranslation( new Vector3( -orbitRadius, 0, 0 ) ) * before;
			return _clip = new LevelClip( AutoStart, Looping, Length, Parts.Select( p => p.Keys.Select( k => (k.x, k.y) ).ToArray() ).ToList(), before, ToMatrix( After ) );
		}

		public void Reset() => _clip = null;
	}

	[Property] public GameObject Pose { get; set; }

	[Property] public List<Clip> Clips { get; set; } = new();

	/// <summary>
	/// Names it the same on every player's machine.
	/// </summary>
	[Property] public string Key { get; set; }

	[Property] public bool Shootable { get; set; }

	/// <summary>
	/// Seconds a knocked down target stays down.
	/// </summary>
	[Property] public float ResetDelay { get; set; } = 3;

	/// <summary>
	/// How far from the middle of its turn a looping part flies, in metres, when the level doesn't say.
	/// </summary>
	[Property, Change( nameof( OnOrbitChanged ) )] public float OrbitRadius { get; set; } = 250;

	/// <summary>
	/// Its bank into the turn, in degrees.
	/// </summary>
	[Property, Change( nameof( OnOrbitChanged ) )] public float OrbitBank { get; set; } = 20;

	/// <summary>
	/// Where a clip fed by gameplay state stands (a flag's height as its point is taken, an automatic door's way open); null,
	/// it holds its first frame.
	/// </summary>
	public float? HeldAt { get; set; }

	[Property] public string EngineSound { get; set; }

	/// <summary>
	/// How loud the engine is, and how far it carries in units.
	/// </summary>
	[Property] public float EngineVolume { get; set; } = 3;
	[Property] public float EngineRange { get; set; } = 60000;

	SoundHandle _engine;

	void OnOrbitChanged( float _, float __ ) { foreach ( var c in Clips ) c.Reset(); }

	Clip _playing;
	float _time;
	TimeUntil _reset;
	bool _down;

	Clip Raise => Clips.FirstOrDefault( c => c.AutoStart || c.Looping );
	// A shot sets it off, even where the level's logic would play it on a timeline.
	Clip KnockDown => Clips.Where( c => !c.AutoStart && !c.Looping ).OrderBy( c => c.Length ).FirstOrDefault();

	FrostbiteLogic _logic;
	Transform _rest;
	bool _following;

	// Once the logic lets go, the part goes back to where it stood, unless a clip of its own then places it.
	bool FollowLogic()
	{
		if ( !Pose.IsValid() ) return false;
		bool was = _following;
		_following = false;
		// Of the clips the logic has played, the one it started last: a door's opening, then its closing.
		Clip latest = null;
		float latestTime = 0;
		int latestOrder = -1;
		foreach ( var clip in Clips )
		{
			if ( clip.Timeline < 0 ) continue;
			_logic ??= Components.GetInAncestors<FrostbiteLogic>();
			if ( _logic is null ) return false;
			float? time = _logic.TimeOf( clip.Timeline ) ?? (_logic.HasPlayed( clip.Timeline ) ? clip.Length : null);
			if ( time is not { } t ) continue;
			int order = _logic.StartOrder( clip.Timeline );
			if ( latest is not null && order <= latestOrder ) continue;
			(latest, latestTime, latestOrder) = (clip, t, order);
		}
		if ( latest is not null )
		{
			Pose.LocalTransform = FrostbiteLevelLoader.ToTransform( latest.Level( OrbitRadius, OrbitBank ).Pose( MathF.Min( latestTime, latest.Length ) ) );
			return _following = true;
		}
		if ( was ) { Pose.LocalTransform = _rest; Play( Raise ); }
		return false;
	}

	public void PlayRole( string role )
	{
		if ( Clips.FirstOrDefault( c => c.Role == role ) is { } clip ) Play( clip );
	}

	protected override void OnStart()
	{
		if ( Pose.IsValid() ) _rest = Pose.LocalTransform;
		Play( Raise );
	}

	void Play( Clip clip )
	{
		_playing = clip;
		_time = 0;
		Apply();
	}

	protected override void OnUpdate()
	{
		if ( _down && _playing is null && _reset )
		{
			_down = false;
			Play( Raise );
		}
		UpdateEngine();
		if ( HeldAt is { } held && Pose.IsValid() && Clips.FirstOrDefault( c => c.Role == LevelClip.Opening || c.AutoStart && !c.Looping && c.Length == 0 ) is { } fed )
		{
			Pose.LocalTransform = FrostbiteLevelLoader.ToTransform( fed.Level( OrbitRadius, OrbitBank ).Pose( held ) );
			return;
		}
		if ( FollowLogic() || _playing is null ) return;

		// A loop by the clock, the same for every player.
		_time = _playing.Looping ? (float)(DateTime.UtcNow.TimeOfDay.TotalSeconds % MathF.Max( _playing.Length, 0.01f )) : _time + Time.Delta;
		Apply();
		if ( !_playing.Looping && _time >= _playing.Length ) _playing = null;
	}

	void UpdateEngine()
	{
		if ( string.IsNullOrEmpty( EngineSound ) || !Pose.IsValid() ) return;
		if ( !_engine.IsValid() && SoundFile.Load( EngineSound ) is { } file )
		{
			_engine = Sound.PlayFile( file, EngineVolume, 1, 0, 0 );
			if ( _engine.IsValid() ) _engine.Distance = EngineRange;
		}
		if ( _engine.IsValid() ) _engine.Position = Pose.WorldPosition;
	}

	protected override void OnDisabled()
	{
		if ( _engine.IsValid() ) _engine.Stop( 0.2f );
		_engine = default;
	}

	void Apply()
	{
		if ( _playing is null || !Pose.IsValid() ) return;
		Pose.LocalTransform = FrostbiteLevelLoader.ToTransform( _playing.Level( OrbitRadius, OrbitBank ).Pose( _playing.Looping ? _time : MathF.Min( _time, _playing.Length ) ) );
	}

	bool CanKnockDown => Shootable && !_down && KnockDown is not null;

	void IDamageable.OnDamage( in DamageInfo damage ) => Shot();

	/// <summary>
	/// Knocks a shootable part down. What rides it (a target's figure, say) takes the hit first, and passes it on here.
	/// </summary>
	internal void Shot()
	{
		if ( CanKnockDown && Key is not null ) RequestKnockDown( Key );
	}

	static FrostbiteMover Find( string key ) => Game.ActiveScene?.GetAllComponents<FrostbiteMover>().FirstOrDefault( m => m.Key == key );

	[Rpc.Host]
	static void RequestKnockDown( string key )
	{
		if ( Find( key ) is { CanKnockDown: true } ) BroadcastKnockDown( key );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void BroadcastKnockDown( string key ) => Find( key )?.StartKnockDown();

	void StartKnockDown()
	{
		if ( _down || KnockDown is not { } knockDown ) return;
		_down = true;
		_reset = knockDown.Length + ResetDelay;
		Play( knockDown );
	}
}
