using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Fb2014;
using Frostbite.Levels;

namespace FrostbiteMounts.PvzGw2;

/// <summary>
/// A mounting implementation for Plants vs. Zombies Garden Warfare 2.
/// </summary>
public sealed class Mount : FrostbiteGameMount
{
	public override string Ident => "pvzgw2";
	public override string Title => "Plants vs. Zombies Garden Warfare 2";
	public override long AppId => 1922560;

	protected internal override FrostbiteFormats Formats => Fb2014Formats.Default;
	protected override string RequiredFile => "Data/layout.toc";
	protected override GameConventions Conventions => PvzGw2Conventions.Value;

	protected override string RegisterGameContent( MountContext context ) =>
		$", {RegisterCharacters( context )} characters, {RegisterLevels( context )} maps, {RegisterSounds( context )} sounds and {RegisterSpeech( context )} lines of speech";

	protected override void ReleaseGameContent()
	{
		PvzNpcClips.Release();
		base.ReleaseGameContent();
	}

	int RegisterCharacters( MountContext context )
	{
		int count = 0;
		foreach ( var (spec, meshes) in PvzCharacterPrefab.Available( Database ) )
		{
			context.Add( ResourceType.Model, PvzCharacterModelLoader.PathOf( spec ), new PvzCharacterModelLoader( spec, meshes ) );
			var prefab = new PvzCharacterPrefab( spec, meshes );
			prefab.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, spec.Path, prefab );
			count++;
		}
		return count;
	}

	// What levels, their logic and props play. Only their type tells sounds from the waves they're made of.
	int RegisterSounds( MountContext context )
	{
		var sounds = Database.FindByRootType( Conventions.SoundRoots, "SoundPatchConfigurationAsset", "SoundPatchAsset" );
		foreach ( var name in sounds )
		{
			// Ambience and music surround you; everything else comes from somewhere.
			if ( StereoFolders.Any( f => name.StartsWith( f, StringComparison.OrdinalIgnoreCase ) ) )
				context.Add( ResourceType.Sound, FrostbiteAmbienceLoader.PathOf( name, false ), new FrostbiteAmbienceLoader( name, false ) );
			context.Add( ResourceType.Sound, FrostbiteAmbienceLoader.PathOf( name, true ), new FrostbiteAmbienceLoader( name, true ) );
			context.Add( ResourceType.Sound, FrostbiteAmbienceLoader.OncePath( name ), new FrostbiteAmbienceLoader( name, true, loop: false ) );
		}
		return sounds.Count;
	}

	static readonly string[] StereoFolders = { "sound/levels/", "sound/music/" };

	// The picture a map's loading screen shows is kept under the screen's own name.
	protected internal override IEnumerable<string> LevelThumbnails( string levelName, LevelDescription description ) =>
		description?.LoadingScreen is { } screen && Database is { } db
			? db.Res.Keys.Where( k => k.StartsWith( screen + "/", StringComparison.OrdinalIgnoreCase ) )
			: Array.Empty<string>();
}
