using System;
using System.Linq;
using Frostbite.Audio;

namespace FrostbiteMounts;

/// <summary>
/// A line of speech as a sound file, in the game's default language. The line itself plays its first take, and every take is
/// below it by number, from 1.
/// </summary>
sealed class FrostbiteSpeechLoader( string line, int take = 0 ) : ResourceLoader<FrostbiteGameMount>
{
	const string Extension = ".vsnd";

	// Where a line is mounted, without the mount:// prefix; its takes are "{line}.vsnd/1.vsnd" and on.
	public static string PathOf( string line ) => line + Extension;

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.Sound;
		if ( take > 0 || !name.EndsWith( Extension, StringComparison.OrdinalIgnoreCase ) || !int.TryParse( name[..^Extension.Length], out int number ) ) return null;
		return number > 0 && number <= (Wave()?.Takes.Count ?? 0) ? new FrostbiteSpeechLoader( line, number ) : null;
	}

	SoundWave Wave()
	{
		try { return SoundWave.Load( Host.Database, line ); }
		catch ( Exception e ) { Log.Trace( $"speech {line}: {e.Message}" ); return null; }
	}

	protected override object Load()
	{
		int index = Math.Max( 0, take - 1 );
		if ( Wave() is not { } wave || index >= wave.Takes.Count || wave.Once( wave.Takes[index] ) is not { Frames: > 0 } pcm ) return null;

		// One channel, so it's heard from where it's said. A pair of channels is one recording, and is averaged; more are a
		// scene's speakers, each on their own, and are added up as far as that doesn't clip.
		var mono = pcm.Mono();
		float gain = pcm.Channels > 2 ? Math.Min( pcm.Channels, 1 / Math.Max( mono.Max( MathF.Abs ), 1e-4f ) ) : 1;
		var samples = mono.Select( v => (short)Math.Clamp( MathF.Round( v * gain * 32768 ), short.MinValue, short.MaxValue ) ).ToArray();
		var bytes = new byte[samples.Length * 2];
		Buffer.BlockCopy( samples, 0, bytes, 0, bytes.Length );
		return SoundFile.FromPcm( Path, bytes, new SoundFile.PcmOptions { Channels = 1, Rate = (uint)pcm.SampleRate, Bits = 16, LoopStart = -1 } );
	}
}
