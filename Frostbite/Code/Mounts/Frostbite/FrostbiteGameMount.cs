using System;
using Frostbite;
using Frostbite.FileSystem;
using Frostbite.Resources;

namespace FrostbiteMounts;

/// <summary>
/// Base for every Frostbite game mount.
/// </summary>
public abstract class FrostbiteGameMount : BaseGameMount
{
	public abstract long AppId { get; }
	public override long? SteamAppId => AppId;
	protected internal abstract FrostbiteFormats Formats { get; }
	protected abstract string RequiredFile { get; }

	BaseFileSystem _fileSystem;

	internal AssetDatabase Database { get; private set; }

	/// <summary>Which reading of the game the mount's resources come from: another each time it mounts, empty until they're all there.</summary>
	public Guid Reading { get; private set; }

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) )
			return;

		// Read-only virtual file system rooted at the game's install folder.
		_fileSystem = context.GetFileSystem( AppId );
		IsInstalled = _fileSystem is not null && _fileSystem.FileExists( RequiredFile );
	}

	protected override Task Mount( MountContext context )
	{
		if ( !IsInstalled )
			return Task.CompletedTask;

		Reading = Guid.Empty;
		ReleaseGameContent();
		FrostbiteModelLoader.Release( Ident );
		LiveResources.Release( Ident );
		FrostbiteLevelLoader.Release( Ident );
		FrostbiteShaderPrograms.Release( Ident );
		FrostbiteGroundCover.Release( Ident );
		_text = null; _textLoaded = false;
		Database?.Dispose();
		Database = null;
		var database = new AssetDatabase( new SteamFileSource( _fileSystem ), Formats )
		{
			Conventions = Conventions,
			Log = s => Log.Info( s ),
			LoadCache = key => Cache.TryGet( key, out var bytes ) ? bytes : null,
			RunOnWorker = work => GameTask.RunInThreadAsync( work ),
			TextureInfo = texture => FrostbiteMaterials.TextureInfo( this, texture ),
			SaveCache = ( key, bytes ) => Cache.Set( key, bytes ),
		};

		// Published only once indexed: a lookup while its indexes fill would read them half built.
		try
		{
			database.Initialize();
		}
		catch ( Exception e )
		{
			Log.Warning( $"{Title}: failed to read game data: {e.Message}" );
			database.Dispose();
			return Task.CompletedTask;
		}
		Database = database;

		var watch = System.Diagnostics.Stopwatch.StartNew();
		int models = 0, textures = 0;
		foreach ( var res in Database.Res.Values )
		{
			if ( res.ResType == MeshSet.ResType )
			{
				// Occluder and helper meshes aren't useful as props.
				if ( res.Name.EndsWith( "_occludermesh", StringComparison.OrdinalIgnoreCase ) ) continue;
				context.Add( ResourceType.Model, res.Name, new FrostbiteModelLoader( res.Name ) );
				models++;
			}
			else if ( Database.IsTexture( res ) )
			{
				context.Add( ResourceType.Texture, res.Name, new FrostbiteTextureLoader( res.Name ) );
				textures++;
			}
		}

		long assets = watch.ElapsedMilliseconds;
		string extra;
		using ( Database.KeepReads( "mount" ) ) extra = RegisterGameContent( context );
		Log.Info( $"{Title}: registered {models} models, {textures} textures{extra} in {watch.ElapsedMilliseconds} ms ({assets} ms for models and textures)" );

		IsMounted = true;
		Reading = Guid.NewGuid();
		return Task.CompletedTask;
	}

	protected virtual string RegisterGameContent( MountContext context ) => "";

	/// <summary>
	/// Registers the game's maps, each with its terrain, sky and colour grade; with <paramref name="displayGrades"/>, for
	/// levels that map their light to the screen themselves, that too.
	/// </summary>
	protected int RegisterLevels( MountContext context, bool displayGrades = false )
	{
		int count = 0;
		foreach ( var level in Frostbite.Levels.LevelReader.FindLevels( Database ) )
		{
			context.Add( ResourceType.Scene, level, new FrostbiteLevelLoader( level ) );
			context.Add( ResourceType.Model, FrostbiteTerrainLoader.NameOf( level ), new FrostbiteTerrainLoader( level ) );
			if ( Database.Formats.TerrainDecals is not null ) context.Add( ResourceType.Model, FrostbiteTerrainDecalLoader.NameOf( level ), new FrostbiteTerrainDecalLoader( level ) );
			context.Add( ResourceType.Material, FrostbiteSkyLoader.NameOf( level ), new FrostbiteSkyLoader( level ) );
			context.Add( ResourceType.Texture, FrostbiteColorGradeLoader.NameOf( level ), new FrostbiteColorGradeLoader( level ) );
			if ( displayGrades ) context.Add( ResourceType.Material, FrostbiteDisplayGradeLoader.NameOf( level ), new FrostbiteDisplayGradeLoader( level ) );
			count++;
		}
		return count;
	}

	/// <summary>
	/// Registers the lines the game's characters say, from <see cref="GameConventions.SpeechFolders"/>.
	/// </summary>
	protected int RegisterSpeech( MountContext context )
	{
		var lines = Database.FindByRootType( Conventions.SpeechFolders, "SoundWaveAsset" );
		foreach ( var line in lines ) context.Add( ResourceType.Sound, FrostbiteSpeechLoader.PathOf( line ), new FrostbiteSpeechLoader( line ) );
		return lines.Count;
	}

	// Textures this game shows for a level, tried after the loading screens in the level's own ui folder.
	protected internal virtual IEnumerable<string> LevelThumbnails( string levelName, Frostbite.Levels.LevelDescription description ) => Array.Empty<string>();

	// A level's menu title where the game's text doesn't name it; null for none.
	protected internal virtual string LevelTitle( string levelName ) => null;

	// Sets up the HUD a level shows whatever is in hand, such as its minimap, given the level's part; false for none.
	protected internal virtual bool ConfigureLevelHud( FrostbiteHud hud ) => false;

	/// <summary>
	/// How the minimap shows a marker a level puts on the map: its icons from the HUD's icon sheet (no one's, the local
	/// team's and the other's) and the team it belongs to, 0 for none. Null leaves it out.
	/// </summary>
	protected internal virtual (string[] Icons, int Team)? MapMarkerIcons( Frostbite.Levels.LevelMapMarker marker ) => null;

	// The paths, names and limits this game follows that its files don't state. The default follows none.
	protected virtual GameConventions Conventions => GameConventions.Default;

	// Drops anything game specific cached outside the mount: statics outlive a hot reload.
	protected virtual void ReleaseGameContent() { }

	/// <summary>
	/// Drops what's kept outside the mount for its levels once no open scene draws anything of its game. All of it is made
	/// again when next asked for.
	/// </summary>
	public void ReleaseUnused()
	{
		if ( Scene.All.Any( Draws ) ) return;
		FrostbiteModelLoader.Release( Ident );
		FrostbiteGlass.Release( Ident );
		// A model that's yet to be collected has to be read again all the same: reading it is what lists its parts and glass.
		LiveResources.Release( Ident );
		FrostbiteLevelLoader.Release( Ident );
		FrostbiteShaderPrograms.ReleaseListed( Ident );
		FrostbiteGroundCover.Release( Ident );
		FrostbiteMovie.Release( Ident );
		FrostbiteEffect.ClearCaches();
	}

	bool Draws( Scene scene ) => scene.IsValid() && scene.GetAllComponents<ModelRenderer>()
		.Any( r => r.Model?.Name?.StartsWith( $"mount://{Ident}/", StringComparison.OrdinalIgnoreCase ) == true );

	protected override void Shutdown()
	{
		Reading = Guid.Empty;
		ReleaseGameContent();
		FrostbiteModelLoader.Release( Ident );
		LiveResources.Release( Ident );
		FrostbiteLevelLoader.Release( Ident );
		FrostbiteShaderPrograms.Release( Ident );
		FrostbiteGroundCover.Release( Ident );
		_text = null; _textLoaded = false;
		Database?.Dispose();
		Database = null;
	}

	Frostbite.Localization _text;
	bool _textLoaded;

	/// <summary>The game's text, from <see cref="GameConventions.TextDatabase"/>.</summary>
	internal Frostbite.Localization Text
	{
		get
		{
			if ( !_textLoaded && Database is { } db ) { _textLoaded = true; _text = Frostbite.Localization.Load( db ); }
			return _text;
		}
	}

	static KeyStore _cache;
	// The engine's global cache: it may be cleared at any time, and everything in it can be rebuilt.
	static KeyStore Cache => _cache ??= KeyStore.CreateGlobalCache();

	/// <summary>Whether a texture is loaded and still in use. Any thread will do.</summary>
	internal bool HasLoaded( string texture ) => LiveResources.Has( $"mount://{Ident}/{texture}.vtex" );

	/// <summary>A texture by name; one that's an array only for what reads it as <paramref name="array"/>.</summary>
	internal Texture LoadTexture( string name, bool array = false )
	{
		var path = $"mount://{Ident}/{name}.vtex";
		if ( GetByPath( path ) is null ) return null;
		var texture = Texture.Load( path, false );
		// A loader that gave up leaves the engine's error texture, which is valid all the same.
		if ( texture is { IsValid: true, IsError: false } ) return array || !FrostbiteTextureLoader.Arrays.ContainsKey( (Ident, name) ) ? texture : null;
		Log.Warning( $"{Ident}: texture {name} didn't load" );
		return null;
	}

	sealed class SteamFileSource( BaseFileSystem fs ) : IGameFileSource
	{
		public bool FileExists( string path ) => fs.FileExists( path );
		public Stream OpenRead( string path ) => fs.OpenRead( path, FileMode.Open );
	}
}
