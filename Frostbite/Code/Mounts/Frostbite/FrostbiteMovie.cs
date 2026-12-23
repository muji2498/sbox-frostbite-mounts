using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading.Tasks;
using Frostbite.Video;

namespace FrostbiteMounts;

/// <summary>
/// Plays the movie a level's screens show. Its picture is three textures the screens' shaders read, kept a frame
/// ahead on a worker thread.
/// </summary>
[Title( "Frostbite Movie" ), Category( "Frostbite" ), Icon( "movie" )]
public sealed class FrostbiteMovie : Component, Component.ExecuteInEditor
{
	[Property] public string Mount { get; set; }

	/// <summary>
	/// The movie's asset in its game.
	/// </summary>
	[Property] public string Movie { get; set; }

	[Property] public bool Loops { get; set; } = true;

	// One a movie, whatever scenes show it: the materials that read its textures are shared between them.
	static readonly ConcurrentDictionary<(string Mount, string Movie), Playback> Playbacks = new();

	static Texture[] _blank;

	Playback _playing;

	/// <summary>Drops the movies of a mount that nothing shows, with their textures.</summary>
	internal static void Release( string mount )
	{
		foreach ( var (key, playback) in Playbacks ) if ( key.Mount == mount && playback.Screens == 0 ) Playbacks.TryRemove( key, out _ );
	}

	protected override void OnEnabled() => Play();

	void Play()
	{
		if ( _playing is not null || Mount is null || Movie is null ) return;
		_playing = Playbacks.GetOrAdd( (Mount, Movie), _ => new() );
		_playing.Screens++;
		_ = _playing.Open( Mount, Movie );
	}

	protected override void OnUpdate()
	{
		Play();
		_playing?.Advance( Loops );
	}

	protected override void OnDisabled()
	{
		if ( _playing is not null && --_playing.Screens == 0 ) _playing.Close();
		_playing = null;
	}

	/// <summary>
	/// The textures of the movie a scene plays, in the order of <see cref="MoviePlanes.All"/>: black where it plays none.
	/// </summary>
	internal static async Task<Texture[]> PlanesIn( Scene scene, string mount )
	{
		if ( scene.GetAllComponents<FrostbiteMovie>().FirstOrDefault( m => m.Mount == mount ) is { } movie )
		{
			movie.Play();
			if ( movie._playing is { } playing )
			{
				await playing.Open( mount, movie.Movie );
				if ( playing.Planes is { } planes ) return planes;
			}
		}
		return _blank ??= New( 1, 1 );
	}

	// Black: the darkest brightness, no colour.
	static Texture[] New( int width, int height )
	{
		Texture Plane( int w, int h, byte value )
		{
			var data = new byte[w * h];
			Array.Fill( data, value );
			return Texture.Create( w, h, ImageFormat.I8 ).WithDynamicUsage().WithData( data ).Finish();
		}
		return new[] { Plane( width, height, 16 ), Plane( Math.Max( width / 2, 1 ), Math.Max( height / 2, 1 ), 128 ), Plane( Math.Max( width / 2, 1 ), Math.Max( height / 2, 1 ), 128 ) };
	}

	sealed class Playback
	{
		// The most frames decoded at once to catch up; a longer stall is let go.
		const int MostAtOnce = 8;

		// How many components play it.
		public int Screens;
		public Texture[] Planes { get; private set; }

		EaMovie _movie;
		Vp6Decoder _decoder;
		Task _opening, _decoding;
		// The frame ready to show, and the next one to decode.
		Vp6Decoder.Frame _ready;
		int _next;
		// Frames due since the last shown.
		float _due;
		RealTimeSince _ticked;

		public Task Open( string mount, string name ) => _opening ??= Read( mount, name );

		// Its textures stay, for the materials that read them.
		public void Close()
		{
			_movie = null;
			_opening = null;
		}

		async Task Read( string mount, string name )
		{
			try
			{
				if ( Sandbox.Mounting.Directory.Get( mount ) is not FrostbiteGameMount game || !await game.PrepareAsync() || game.Database is not { } db ) return;
				EaMovie movie = null;
				string why = null;
				await GameTask.RunInThreadAsync( () =>
				{
					var data = db.GetPartition( name )?.Root?["ChunkGuid"] is Guid chunk ? db.GetChunkData( chunk ) : null;
					if ( data is null ) why = "it isn't in the game's data";
					else movie = EaMovie.Read( data, out why );
				} );
				if ( movie is null )
				{
					Log.Warning( $"{mount}: {name} can't be played: {why}" );
					return;
				}
				if ( Screens == 0 ) return;
				if ( _decoding is { IsCompleted: false } ) await _decoding;
				// Coded in whole macroblocks.
				Planes ??= New( (movie.Width + 15) / 16 * 16, (movie.Height + 15) / 16 * 16 );
				(_decoder, _ready, _decoding, _next, _due, _ticked) = (new(), null, null, 0, 0, 0);
				_movie = movie;
			}
			catch ( Exception e ) { Log.Warning( $"{mount}: {name} can't be played: {e.Message}" ); }
		}

		// Shows the frame that's due and starts on the one after. Asked more than once a frame, it does nothing more.
		public void Advance( bool loops )
		{
			if ( _movie is not { } movie ) return;
			_due = MathF.Min( _due + _ticked * movie.FrameRate, MostAtOnce );
			_ticked = 0;
			if ( _decoding is { IsCompleted: false } ) return;
			if ( _decoding is { IsFaulted: true } )
			{
				Log.Warning( $"Movie stopped at frame {_next}: {_decoding.Exception?.InnerException?.Message}" );
				_movie = null;
				return;
			}
			if ( _ready is { } frame )
			{
				if ( _due < 1 ) return;
				Planes[0].Update( frame.Y );
				Planes[1].Update( frame.V );
				Planes[2].Update( frame.U );
				_ready = null;
				_due -= 1;
			}
			if ( _next >= movie.Frames.Count && !loops ) return;
			// Those it's late for are decoded, for what follows is predicted from them, and passed over.
			int count = 1 + (int)_due;
			_due -= count - 1;
			_decoding = GameTask.RunInThreadAsync( () =>
			{
				Vp6Decoder.Frame last = null;
				for ( int i = 0; i < count; i++ )
				{
					if ( _next >= movie.Frames.Count )
					{
						if ( !loops ) break;
						_next = 0;
					}
					var (at, length) = movie.Frames[_next++];
					last = _decoder.Decode( movie.Data, at, length );
				}
				_ready = last;
			} );
		}
	}
}
