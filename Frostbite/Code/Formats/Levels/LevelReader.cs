using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Levels;

// Inside the namespace so these win over s&box's global vector types.

public sealed record LevelDescription( string NameId, int SortIndex, string LoadingScreen = null );

public sealed record LevelSpawn( Matrix Transform, string GameMode, bool Alternate = false );

public readonly record struct LevelWater( Matrix Transform, string Shader, float Waves, int Enabled = -1 );

/// <summary>
/// A placed mesh, and which of the level's movers, switches and so on it goes by; -1 for none.
/// </summary>
/// <param name="Fixture">The parts of it that go with a wall they're on as it breaks, each by itself: none for one that goes whole, null for one that stays.</param>
public readonly record struct LevelMesh( string Mesh, Matrix Transform, int Mover = -1, int Explosive = -1, int Enabled = -1, int Visible = -1, int Breakable = -1,
	int Animation = -1, int[] ShaderValues = null, int Destructible = -1, bool Loose = false, uint Variation = 0, bool Ladder = false,
	int Structure = -1, int[] Fixture = null );

/// <summary>
/// A placed light. A Photometric one's Color is in candela, and falls off by the squared distance in meters plus Offset.
/// Bounces is whether what it lights sends its light on.
/// </summary>
public readonly record struct LevelLight( Matrix Transform, Vector3 Color, float Radius, bool Spot, float ConeOuter, float ConeInner,
	bool Shadows, bool Specular, int Enabled = -1, int Mover = -1, bool Photometric = false, float Offset = 0, bool Diffuse = true, bool Bounces = true );

/// <summary>
/// The movie a level's screens show, by the name of its asset.
/// </summary>
public sealed record LevelMovie( string Name, bool Loops );

public readonly record struct LevelEffect( string Effect, Matrix Transform, bool AutoStart );

/// <summary>
/// Reads a Frostbite level: LevelData -> SubWorldData -> WorldPartData / LayerData -> object blueprints.
/// A static model group's members carry their InstanceTransforms, or leave them to the group's havok asset,
/// whose instance array holds a 64 byte record per instance: an hkQsTransform, then child shape, filter info and user data.
/// </summary>
public sealed partial class LevelReader
{
	readonly AssetDatabase _db;
	readonly HashSet<string> _visited = new( StringComparer.OrdinalIgnoreCase );
	// Sub worlds the level names but not for how it's read: its night's, by day.
	readonly HashSet<string> _leftOut = new( StringComparer.OrdinalIgnoreCase );
	// The level's weather sub worlds, read once the level is: only the best ranked one loads.
	readonly List<(int Rank, EbxObject Reference, EbxPartition Partition, Matrix Parent)> _weathers = new();

	public List<LevelMesh> Meshes { get; } = new();
	public List<LevelWater> Waters { get; } = new();
	public LevelMovie Movie { get; private set; }
	public string Terrain { get; private set; }

	// Where the terrain sits; its heights are relative to it.
	public Matrix TerrainTransform { get; private set; } = Matrix.Identity;

	// The level's extent in X and Z (LevelData.WorldSizeXZ, metres, centred on the origin).
	public float WorldSize { get; private set; } = 8192;

	public List<LevelSpawn> SpawnPoints { get; } = new();

	// Where players start: in the combat area the mode begins with, as a mode parks the spawns it has no use for outside.
	// There, the preferred kind of spawn where the mode has it, else the alternate ones, which stand where the players of
	// a mode without bases come in.
	public IEnumerable<Matrix> PlayerSpawns
	{
		get
		{
			var areas = MapAreas.Where( a => !a.Restricted && a.Stage <= 0 ).ToList();
			var played = SpawnPoints.Where( s => areas.Any( a => Encloses( a.Points, s.Transform.Translation ) ) ).ToList();
			if ( played.Count == 0 ) played = SpawnPoints;
			var preferred = _db.Conventions.PreferredSpawnGameMode is { } kind
				? played.Where( s => string.Equals( s.GameMode, kind, StringComparison.OrdinalIgnoreCase ) ).ToList() : new();
			if ( preferred.Count == 0 && areas.Count > 0 ) preferred = played.Where( s => s.Alternate ).ToList();
			return (preferred.Count > 0 ? preferred : played).Select( s => s.Transform );
		}
	}

	public List<LevelLight> Lights { get; } = new();
	public List<LevelEffect> Effects { get; } = new();
	public Dictionary<string, int> Skipped { get; } = new();
	public LevelEnvironment Environment { get; private set; }
	readonly List<(EbxPartition Blueprint, (Guid, Guid) Reference)> _environments = new();

	public IEnumerable<(string Name, bool Driven)> EnvironmentSources =>
		_environments.Select( e => (e.Blueprint.Root?["Name"] as string, _driven.Contains( e.Reference )) );

	public List<string> Warnings { get; } = new();

	LevelReader( AssetDatabase db ) => _db = db;

	public static LevelDescription Describe( AssetDatabase db, string levelName )
	{
		if ( DescriptionOf( db, levelName ) is not { } name ) return null;
		var root = db.GetPartition( name )?.Root;
		if ( (Deref( root?["Description"] ) ?? root?.GetArray( "LevelDescriptions" ).Select( Deref ).FirstOrDefault()) is not { } description ) return null;

		int sortIndex = -1;
		string loadingScreen = null;
		if ( description["Components"] is IEnumerable<object> components )
			foreach ( var component in components.Select( Deref ) )
			{
				if ( component?.Type != "UILevelDescriptionComponent" ) continue;
				if ( component["SortIndex"] is int index ) sortIndex = index;
				if ( component["MPLoadingAssetPath"] is string { Length: > 0 } screen ) loadingScreen = screen;
			}
		return new LevelDescription( description["Name"] as string, sortIndex, loadingScreen );
	}

	/// <summary>
	/// The game's maps: its levels, less those its conventions say aren't played as one.
	/// </summary>
	public static IEnumerable<string> FindLevels( AssetDatabase db ) => AllLevels( db ).Where( level => !GameConventions.Mentions( level, db.Conventions.SkippedLevelWords ) );

	/// <summary>
	/// Every level the game has, its menus' among them.
	/// </summary>
	public static IReadOnlyList<string> AllLevels( AssetDatabase db ) => db.CachedNames( "frostbite-leveldata", "levels", () => ReadLevels( db ) );

	// Wherever a game keeps them, levels have their description beside them: only what has one is read for its type.
	static IEnumerable<string> ReadLevels( AssetDatabase db )
	{
		foreach ( var name in db.Ebx.Keys )
		{
			if ( DescriptionOf( db, name ) is null ) continue;
			string type;
			try { type = new EbxReader( db.GetEbxData( name ) ).RootType; }
			catch { continue; }
			if ( type == "LevelData" ) yield return name;
		}
	}

	/// <summary>
	/// Reads a level for one of its game modes: the one asked for where the level has it, else the game's preferred mode,
	/// else the first the level has.
	/// </summary>
	public static LevelReader Read( AssetDatabase db, string levelName, string gameMode = null, string timeOfDay = null )
	{
		var reader = new LevelReader( db ) { _campaign = GameConventions.Under( levelName, db.Conventions.CampaignLevelRoots ) };
		var level = db.GetPartition( levelName );
		if ( level?.Root is not { Type: "LevelData" } ) throw new InvalidOperationException( $"{levelName} isn't a level" );
		reader.WorldSize = Convert.ToSingle( level.Root["WorldSizeXZ"] ?? 8192f );
		var modes = GameModes( db, levelName );
		reader.AvailableGameModes = modes;
		var preferred = db.Conventions.PreferredGameModes.Select( c => modes.FirstOrDefault( m => m.Equals( c, StringComparison.OrdinalIgnoreCase ) ) )
			.FirstOrDefault( m => m is not null ) ?? modes.FirstOrDefault();
		reader._gameMode = modes.FirstOrDefault( m => m.Equals( gameMode, StringComparison.OrdinalIgnoreCase ) ) ?? preferred;
		reader.AvailableTimes = TimesOfDay( db, levelName );
		reader.ReadOptions( levelName, timeOfDay );
		reader.ReadWorld( level, level.Root, Matrix.Identity );
		reader.ReadWeather();
		reader.ReadGameModeLayers( levelName );
		if ( preferred is not null && !preferred.Equals( reader._gameMode, StringComparison.OrdinalIgnoreCase ) && reader.SpawnsParked() )
			reader.BorrowSpawns( levelName, preferred );
		reader.ResolveLogic();
		reader.ResolveCapturePoints( level.Root, levelName );
		reader.ResolveMap();
		reader.LinkMoverTimelines();
		reader.HangFromMounts();
		// Environments something switches on or fades aren't the level's: only the undriven ones apply everywhere.
		var steady = reader._environments.Where( e => !reader._driven.Contains( e.Reference ) ).Select( e => e.Blueprint ).ToList();
		var all = reader._environments.Select( e => e.Blueprint ).ToList();
		reader.Environment = LevelEnvironment.Blend( db, steady );
		if ( reader.Environment is null )
		{
			steady = db.Conventions.SwitchedEnvironmentsStartAlone ? LevelEnvironment.Fullest( all ) : all;
			reader.Environment = LevelEnvironment.Blend( db, steady );
		}
		reader.ResolveFades( steady );
		if ( db.Conventions.AreaEnvironments ) reader.ResolveInteriors( steady );
		reader.ResolveSounds();
		return reader;
	}

	void ReadWorld( EbxPartition partition, EbxObject world, Matrix parent )
	{
		var outerBlueprint = _blueprint;
		_blueprint = partition.Root?["Name"] as string ?? _blueprint;
		var outerValues = ReadInterfaceValues( world, parent );
		var outerWorld = _currentWorld;
		var outerSpawned = _spawnedAtStart;
		var outerSpawnedGuids = _spawnedAtStartGuids;
		_currentWorld = world;
		_spawnedAtStart = new( ReferenceEqualityComparer.Instance );
		_spawnedAtStartGuids = new();
		var outerBindings = ReadLogic( partition, world, parent );
		KeepWorld( world );
		ReadConnections( partition, world );
		KeepLinks( world, parent );
		_blueprintStack.Add( partition.Root?["Name"] as string );
		int door = ReadDoor( world, parent );
		ReadStartPoses( world );
		ReadAutomaticDoors( world, parent );
		_roles.Clear();
		int outer = _door;
		if ( door >= 0 ) _door = door;
		try
		{
			foreach ( var value in world.GetArray( "Objects" ) )
			{
				if ( Deref( value ) is { } o ) { if ( _db.Conventions.LevelLayers ) _externalObjects.Add( o ); ReadObject( partition, o, parent ); }
				// An object another partition holds (a layer's terrain or environment, listed by the level): read there, once.
				else if ( _db.Conventions.LevelLayers && value is EbxPointer { External: { } x } && Resolve( value ) is { } owner
					&& owner.Objects.FirstOrDefault( e => e.InstanceGuid == x.ClassGuid ) is { } external && _externalObjects.Add( external ) )
					ReadObject( owner, external, parent );
			}
		}
		finally
		{
			_blueprintStack.RemoveAt( _blueprintStack.Count - 1 );
			_door = outer; _bindings = outerBindings; _currentWorld = outerWorld; _blueprint = outerBlueprint; _fieldValues = outerValues;
			_spawnedAtStart = outerSpawned; _spawnedAtStartGuids = outerSpawnedGuids;
		}
	}

	bool _campaign;
	EbxObject _currentWorld;
	readonly HashSet<EbxObject> _externalObjects = new();

	void ReadObject( EbxPartition partition, EbxObject o, Matrix parent )
	{
		if ( Waits( partition, o ) ) { Count( $"waits to be spawned: {NameOf( o["Blueprint"] ) ?? o.Type} in {_db.ResolveFileGuid( partition.FileGuid, "" )}" ); return; }
		switch ( o.Type )
		{
			case "SubWorldReferenceObjectData":
				// PC sub levels only; a campaign level's stream in by the story, so they're all read.
				if ( !Included( o ) ) { _leftOut.Add( o["BundleName"] as string ?? "" ); Count( $"sub world not in {string.Join( ", ", _options.Values.Where( v => v.Length > 0 ) )}: {o["BundleName"]}" ); return; }
				if ( o["BundleName"] is string skipped && SkippedSubWorld( skipped ) )
				{ _leftOut.Add( skipped ); Count( $"sub world skipped: {skipped}" ); return; }
				if ( !o.Get( "AutoLoad", false ) && o.Get( "IsWin32SubLevel", true ) && !o.Get( "Excluded", false ) && WeatherRank( o["BundleName"] as string ) is >= 0 and var rank )
				{ _weathers.Add( (rank, o, partition, parent) ); return; }
				bool loaded = o.Get( "AutoLoad", false ) || _campaign || ForGameMode( o );
				bool spawned = !loaded && SpawnedForGameMode( o );
				if ( o.Get( "IsWin32SubLevel", true ) && (loaded || spawned) && !o.Get( "Excluded", false ) && o["BundleName"] is string bundle && _visited.Add( bundle ) )
				{
					if ( spawned ) KeepSpawned( partition, o );
					var sub = _db.GetPartition( bundle );
					if ( sub?.Root is { } subRoot ) Enter( o, () => ReadWorld( sub, subRoot, Transform( o ) * parent ), partition.FileGuid );
				}
				else Count( $"sub world not loaded: {o["BundleName"]} win32 {o.Get( "IsWin32SubLevel", true )} auto {o.Get( "AutoLoad", false )} excluded {o.Get( "Excluded", false )}" );
				return;

			case "StaticModelGroupEntityData":
				ReadStaticModelGroup( partition, o, parent );
				return;

			case "WaterInteractEntityData":
				if ( o.Get( "Enabled", true ) && o.Get( "Visible", true ) && o.GetObject( "Transform" ) is { } waterTransform )
					Waters.Add( new LevelWater( ToMatrix( waterTransform ) * parent,
						o["Shader"] is EbxPointer { External: { } shader } ? _db.ResolveFileGuid( shader.FileGuid, "" ) : null,
						o.Get( "WaveAmplitudeScale", 1f ), _enabledSwitch ) );
				return;

			case "TerrainEntityData":
				if ( Terrain is null && o["TerrainAsset"] is EbxPointer { External: { } terrain } )
				{
					Terrain = _db.ResolveFileGuid( terrain.FileGuid, "" );
					TerrainTransform = (o["Transform"] is EbxObject lt ? ToMatrix( lt ) : Matrix.Identity) * parent;
				}
				return;

			case "StaticEnlightenEntityData":
				ReadBakedLight( o );
				return;

			case "DynamicEnlightenEntityData":
				if ( o.Get( "Enable", true ) && NameOf( o["EnlightenData"] ) is { } scene ) _lightScenes.Add( scene );
				return;

			case "IndirectCubeMapData":
				ReadReflection( partition, o, parent );
				return;

			case "MovieEntityData":
				if ( Movie is null && o["Movie"] is EbxPointer { External: { } shown } && _db.ResolveFileGuid( shown.FileGuid, "" ) is { } movieName )
					Movie = new LevelMovie( movieName, o.Get( "IsLooping", false ) );
				return;

			case "CapturePointEntityData":
				ReadCapturePoint( o, parent );
				return;

			case "MapMarkerEntityData":
				KeepMarker( o, parent );
				return;

			case "CombatAreaTriggerEntityData":
				KeepAreaTrigger( o );
				return;

			case "CharacterSpawnReferenceObjectData":
				if ( !o.Get( "Excluded", false ) ) SpawnPoints.Add( new LevelSpawn( Transform( o ) * parent, GameModeOf( _db.ResolveFileGuid( partition.FileGuid, "" ) ) ) );
				return;

			case "SoundEntityData":
			case "SoundAreaEntityData":
			case "VolumeVectorShapeData":
			case "LocatorEntityData":
				KeepForSound( partition, o, parent );
				return;

			case "PointLightEntityData":
			case "SpotLightEntityData":
			case var _ when IsLamp( o ):
				if ( DrivenBy( o, partition.FileGuid ) is null ) ReadLight( o, PlacementOf( o ) * parent );
				else Enter( o, () => ReadDriven( o, partition.FileGuid, parent, at => ReadLight( o, at ) ), partition.FileGuid );
				return;

			case "EffectReferenceObjectData":
				if ( !o.Get( "Excluded", false ) && o["Blueprint"] is EbxPointer { External: { } effect } && _db.ResolveFileGuid( effect.FileGuid, "" ) is { } effectName )
					Effects.Add( new LevelEffect( effectName, Transform( o ) * parent, o.Get( "AutoStart", true ) ) );
				return;

			case "VisualEnvironmentReferenceObjectData":
				if ( !o.Get( "Excluded", false ) ) ReadEnvironment( partition, o );
				return;

			case "WorldPartReferenceObjectData":
			case "ReferenceObjectData":
			case "SpatialReferenceObjectData":
			case "ObjectReferenceObjectData" when _db.Conventions.LevelLayers:
			case "SpatialPrefabReferenceObjectData" when _db.Conventions.LevelLayers:
			case "PrefabReferenceObjectData" when _db.Conventions.LevelLayers:
			case "LayerReferenceObjectData" when _db.Conventions.LevelLayers:
			case "VehicleSpawnReferenceObjectData":
				if ( o.Get( "Excluded", false ) ) return;
				if ( _disabledAtStart.Contains( o ) ) { Count( $"switched off at start: {(Resolve( o["Blueprint"] )?.Root?["Name"] as string)}" ); return; }
				var external = Resolve( o["Blueprint"] );
				if ( external is null && o.GetObject( "Blueprint" ) is null )
				{
					Count( $"unresolved blueprint: {o.Type} in {_db.ResolveFileGuid( partition.FileGuid, "" )} {o.InstanceGuid} -> {(o["Blueprint"] is EbxPointer { External: { } x } ? _db.ResolveFileGuid( x.FileGuid, "" ) ?? x.FileGuid.ToString() : o["Blueprint"]?.ToString() ?? "null")}" );
					return;
				}
				Enter( o, () => ReadDriven( o, partition.FileGuid, parent, world => ReadBlueprint( external?.Root ?? o.GetObject( "Blueprint" ), external ?? partition, world ) ), partition.FileGuid );
				return;

			case var spawn when Array.IndexOf( _db.Conventions.SpawnEntityTypes, spawn ) >= 0:
				// Those a battle's logic switches on as it moves along too: they're all places to start from.
				if ( o.GetObject( "Transform" ) is { } spawnTransform )
					SpawnPoints.Add( new LevelSpawn( ToMatrix( spawnTransform ) * parent, _gameMode, Alternate: true ) );
				return;

			default:
				if ( o.Type == "LogicReferenceObjectData" ) KeepLogicPrefab( o );
				Count( o.Type.EndsWith( "ReferenceObjectData" ) && o["Blueprint"] is EbxPointer { External: { } b }
					? $"{o.Type} {_db.ResolveFileGuid( b.FileGuid, "" )}" : o.Type.EndsWith( "ReferenceObjectData" ) ? $"{o.Type} in {_db.ResolveFileGuid( partition.FileGuid, "" )} {o["Blueprint"]?.GetType().Name} {o.InstanceGuid}" : o.Type );
				return;
		}
	}

	// The level's description: beside it, platform suffixed or not.
	internal static string DescriptionOf( AssetDatabase db, string levelName ) =>
		new[] { "/description_win32", "/description" }.Select( suffix => levelName + suffix ).FirstOrDefault( db.Ebx.ContainsKey );

	public static List<string> GameModes( AssetDatabase db, string levelName ) => OptionsOf( db, levelName, GameModeCategory );

	const string GameModeCategory = "GameMode";

	// What a level's description lists under one of its categories: its game modes, the times of day it has.
	static List<string> OptionsOf( AssetDatabase db, string levelName, string category )
	{
		if ( DescriptionOf( db, levelName ) is not { } name || db.GetPartition( name )?.Root is not { } root ) return new();
		return root.GetArray( "Categories" ).Select( Deref ).Where( c => category.Equals( c?["Category"] as string, StringComparison.OrdinalIgnoreCase ) )
			.SelectMany( c => c.GetArray( "Mode" ).OfType<string>() ).ToList();
	}

	// The option the level is read for under each of its categories, its game mode's among them.
	readonly Dictionary<string, string> _options = new( StringComparer.OrdinalIgnoreCase );

	const string TimeOfDayCategory = "TOD";

	/// <summary>Every time of day the level's description lists, in its order.</summary>
	public static IReadOnlyList<string> TimesOfDay( AssetDatabase db, string levelName ) => OptionsOf( db, levelName, TimeOfDayCategory );

	void ReadOptions( string levelName, string timeOfDay = null )
	{
		if ( _gameMode is not null ) _options[GameModeCategory] = _gameMode;
		foreach ( var (category, wanted) in _db.Conventions.LevelOptions )
		{
			var options = OptionsOf( _db, levelName, category );
			_options[category] = wanted.Length == 0 || options.Contains( wanted, StringComparer.OrdinalIgnoreCase ) ? wanted : options.FirstOrDefault() ?? wanted;
		}
		if ( timeOfDay is not null && AvailableTimes.FirstOrDefault( t => t.Equals( timeOfDay, StringComparison.OrdinalIgnoreCase ) ) is { } chosen )
			_options[TimeOfDayCategory] = chosen;
	}

	static readonly string[] DaySubWorldEndings = { "/day", "_day" };

	bool SkippedSubWorld( string bundle )
	{
		var endings = string.Equals( TimeOfDay, "Night", StringComparison.OrdinalIgnoreCase ) && _db.Conventions.SkippedSubWorldEndings.Length > 0
			? DaySubWorldEndings : _db.Conventions.SkippedSubWorldEndings;
		return endings.Any( e => bundle.EndsWith( e, StringComparison.OrdinalIgnoreCase ) );
	}

	// The mode the level is read for; its own layers, and only the sub worlds it includes, are read.
	string _gameMode;

	/// <summary>The game mode the level was read for, null where it has none.</summary>
	public string GameMode => _gameMode;

	/// <summary>The time of day the level was read for, null where it has none.</summary>
	public string TimeOfDay => _options.GetValueOrDefault( TimeOfDayCategory );

	/// <summary>Every game mode the level's description lists, in its order.</summary>
	public IReadOnlyList<string> AvailableGameModes { get; private set; } = Array.Empty<string>();

	/// <summary>Every time of day the level's description lists, in its order.</summary>
	public IReadOnlyList<string> AvailableTimes { get; private set; } = Array.Empty<string>();

	// A spawn stands away from the level with fewer of its meshes than this within ParkedRadius metres, or more than
	// that far below all but the lowest few of them: a pile of a mode's props parked with it (its objectives, say) is
	// meshes too, but few.
	const int ParkedMeshes = 10;
	const float ParkedRadius = 100;

	// Whether every spawn stands away from the level's meshes, as a mode whose players the game places some other way
	// parks them (under the map, say).
	bool SpawnsParked()
	{
		if ( SpawnPoints.Count == 0 || Meshes.Count == 0 ) return false;
		var at = Meshes.Select( m => m.Transform.Translation ).ToList();
		var low = at.Select( p => p.y ).OrderBy( y => y ).ElementAt( at.Count / 20 );
		return SpawnPoints.All( s => s.Transform.Translation is var p
			&& (p.y < low - ParkedRadius || at.Count( m => (m - p).Length < ParkedRadius ) < ParkedMeshes) );
	}

	// The spawns of another of the level's modes in place of parked ones: only that mode's layer is read for them.
	void BorrowSpawns( string levelName, string mode )
	{
		var other = new LevelReader( _db ) { _campaign = _campaign, _gameMode = mode };
		other.ReadOptions( levelName );
		try { other.ReadGameModeLayers( levelName ); }
		catch ( Exception e ) { Warnings.Add( $"couldn't read {mode}'s spawns: {e.Message}" ); return; }
		if ( other.SpawnPoints.Count == 0 ) return;
		Count( $"spawns parked in {_gameMode}: {mode}'s used" );
		SpawnPoints.Clear();
		SpawnPoints.AddRange( other.SpawnPoints );
	}

	// A sub world can name the game modes that stream it in (its "GameMode" inclusion criterion): a mode's blockers and props.
	// The level's other options stream sub worlds in the same way; a criterion with no options leaves it to the others.
	bool Included( EbxObject reference )
	{
		if ( Deref( reference["InclusionSettings"] ) is not { } inclusion ) return true;
		foreach ( var setting in inclusion.GetArray( "Settings" ).Select( Deref ) )
		{
			if ( setting is null || Find( setting["Criterion"] )?["Name"] is not string criterion || !_options.TryGetValue( criterion, out var chosen ) ) continue;
			var options = setting.GetArray( "EnabledOptions" );
			if ( options.Count > 0 && !options.OfType<string>().Contains( chosen, StringComparer.OrdinalIgnoreCase ) ) return false;
		}
		return true;
	}

	// Which of the game's weathers a sub world holds, by its name's end: its rank in the preference, -1 for none.
	int WeatherRank( string bundle )
	{
		if ( bundle is null ) return -1;
		var end = bundle[(bundle.LastIndexOf( '/' ) + 1)..];
		var words = _db.Conventions.WeatherSubWorldWords;
		for ( int i = 0; i < words.Length; i++ )
			if ( end.Contains( words[i], StringComparison.OrdinalIgnoreCase ) ) return i;
		return -1;
	}

	void ReadWeather()
	{
		if ( _weathers.Count == 0 ) return;
		var (_, reference, partition, parent) = _weathers.OrderBy( w => w.Rank ).First();
		foreach ( var other in _weathers.Where( w => w.Reference != reference ) ) Count( $"weather not loaded: {other.Reference["BundleName"]}" );
		if ( reference["BundleName"] is not string bundle || !_visited.Add( bundle ) || _db.GetPartition( bundle ) is not { Root: { } root } sub ) return;
		Count( $"weather loaded: {bundle}" );
		Enter( reference, () => ReadWorld( sub, root, Transform( reference ) * parent ), partition.FileGuid );
	}

	// A sub world for the level's mode that the mode loads, not the level: one naming the mode, or holding one that does.
	bool ForGameMode( EbxObject reference, int depth = 0 )
	{
		if ( !_db.Conventions.GameModeSubWorlds || _gameMode is null || depth > 2 ) return false;
		if ( NamesGameMode( reference ) ) return true;
		if ( Deref( reference["InclusionSettings"] ) is not null || reference["BundleName"] is not string bundle || !_db.Ebx.ContainsKey( bundle ) ) return false;
		return _db.GetPartition( bundle )?.Objects.Any( o => o.Type == "SubWorldReferenceObjectData" && ForGameMode( o, depth + 1 ) ) == true;
	}

	bool NamesGameMode( EbxObject reference )
	{
		if ( Deref( reference["InclusionSettings"] ) is not { } inclusion ) return false;
		foreach ( var setting in inclusion.GetArray( "Settings" ).Select( Deref ) )
			if ( setting is not null && setting.GetArray( "EnabledOptions" ).OfType<string>().Any( m => m.Equals( _gameMode, StringComparison.OrdinalIgnoreCase ) ) ) return true;
		return false;
	}

	// The game streams in a mode's layers: sub worlds beside the level that nothing in it references.
	void ReadGameModeLayers( string levelName )
	{
		var folder = levelName[..(levelName.LastIndexOf( '/' ) + 1)];
		var layers = new List<string>();
		foreach ( var key in _db.Ebx.Keys )
		{
			if ( !key.StartsWith( folder, StringComparison.OrdinalIgnoreCase ) || key.IndexOf( '/', folder.Length ) >= 0 || _visited.Contains( key ) ) continue;
			try { if ( new EbxReader( _db.GetEbxData( key ) ).RootType == "SubWorldData" ) layers.Add( key ); }
			catch { }
		}
		if ( layers.Count == 0 ) return;

		var modes = GameModes( _db, levelName );
		var mode = _gameMode;
		var named = layers.Where( l => mode is not null && l[folder.Length..].Equals( mode, StringComparison.OrdinalIgnoreCase ) ).ToList();
		var chosen = named.Count > 0 ? named : modes.Count == 1 ? layers.Where( l => !_leftOut.Contains( l ) ).ToList() : new List<string>();

		foreach ( var layer in chosen )
		{
			if ( !_visited.Add( layer ) || _db.GetPartition( layer ) is not { Root: { } root } partition ) continue;
			if ( !root.Get( "IsWin32SubLevel", true ) ) continue;
			ReadWorld( partition, root, Matrix.Identity );
		}
		foreach ( var layer in layers.Except( chosen ) ) Count( $"game mode layer not loaded: {layer}" );
	}

	void ReadEnvironment( EbxPartition partition, EbxObject reference )
	{
		if ( Resolve( reference["Blueprint"] ) is { Root.Type: "VisualEnvironmentBlueprint" } blueprint && !_environments.Any( e => e.Blueprint == blueprint ) )
			_environments.Add( (blueprint, (partition.FileGuid, reference.InstanceGuid)) );
	}

	void ReadBlueprint( EbxObject blueprint, EbxPartition partition, Matrix world )
	{
		if ( blueprint is null ) { Count( "unresolved blueprint" ); return; }

		switch ( blueprint.Type )
		{
			case "WorldPartData":
			case "LayerData" when _db.Conventions.LevelLayers:
				ReadWorld( partition, blueprint, world );
				// A layer's spawns are reached through its logic's connections, not its object list.
				foreach ( var o in partition.Objects )
					if ( Array.IndexOf( _db.Conventions.SpawnEntityTypes, o.Type ) >= 0 && _externalObjects.Add( o ) ) ReadObject( partition, o, world );
				return;

			case "PrefabBlueprint":
			case "SpatialPrefabBlueprint":
				ReadWorld( partition, blueprint, world );
				return;

			case "ObjectBlueprint":
			case "VehicleBlueprint":
				var entity = Deref( blueprint["Object"] );
				if ( entity is null ) { Count( "ObjectBlueprint without object" ); return; }
				if ( MeshOf( entity ) is { } mesh )
				{
					if ( _mover >= 0 && blueprint.Type == "VehicleBlueprint" && EngineSoundOf( partition ) is { } engine )
						Movers[_mover] = Movers[_mover] with { EngineSound = engine };
					int explosive = ExplosiveOf( blueprint, entity );
					int outerAnimation = _animation;
					if ( _animation < 0 ) _animation = OwnAnimation( blueprint );
					// A dynamic model is one physics moves: knocked over, pushed about.
					bool loose = entity.Type == "DynamicModelEntityData" && explosive < 0;
					try { AddMesh( mesh, world, explosive, destructible: explosive < 0 ? DestructibleOf( entity ) : -1, loose: loose, ladder: IsLadder( entity ), structure: StructureOf( entity ), fixture: FixtureOf( entity ) ); }
					finally { _animation = outerAnimation; }
				}
				else Count( "ObjectBlueprint " + entity.Type );
				return;

			default:
				Count( blueprint.Type );
				return;
		}
	}

	// Static and breakable models, trees (in their rest pose) and cable proxies all name it Mesh.
	string MeshOf( EbxObject entity ) => MeshName( entity["Mesh"] );

	// A model soldiers climb carries a ladder component; the model's own shape is the ladder.
	static bool IsLadder( EbxObject entity ) =>
		entity?.GetArray( "Components" ).Select( Deref ).Any( c => c?.Type == "LadderComponentData" && !c.Get( "Excluded", false ) ) == true;

	readonly Dictionary<EbxObject, int> _ownAnimation = new( ReferenceEqualityComparer.Instance );

	// An animation in the object's own blueprint that starts by itself and loops, with no ExternalTime feeding it.
	int OwnAnimation( EbxObject blueprint )
	{
		var fed = blueprint.GetArray( "PropertyConnections" ).Select( Deref ).Where( c => c is not null && ToInt( c["TargetFieldId"] ) == ExternalTimeField )
			.Select( c => Deref( c["Target"] ) ).ToHashSet( ReferenceEqualityComparer.Instance );
		foreach ( var c in blueprint.GetArray( "LinkConnections" ).Select( Deref ) )
		{
			if ( Deref( c?["Source"] ) is not { Type: "ModelAnimationEntityData" } anim || !anim.Get( "AutoStart", false ) || !anim.Get( "Looping", false ) || fed.Contains( anim ) ) continue;
			if ( _ownAnimation.TryGetValue( anim, out var index ) ) return index;
			if ( anim["AnimationSet"] is not EbxPointer { External: { } external } || _db.ResolveFileGuid( external.FileGuid, "" ) is not { } set ) continue;
			Animations.Add( new LevelAnimation( -1, true, set, AutoStart: true ) );
			return _ownAnimation[anim] = Animations.Count - 1;
		}
		return -1;
	}

	void ReadStaticModelGroup( EbxPartition partition, EbxObject group, Matrix parent )
	{
		var members = group.GetArray( "MemberDatas" ).Select( Deref ).ToList();
		Dictionary<int, Matrix> parts = null;
		var breakable = BreakablesOf( group, _currentWorld, members );

		for ( int index = 0; index < members.Count; index++ )
		{
			var member = members[index];
			if ( member is null ) continue;
			var mesh = MeshName( member["MeshAsset"] );
			var type = Find( member["MemberType"] );
			var destructible = DestructibleOf( type );
			int structure = StructureOf( type );
			var fixture = FixtureOf( type );
			bool ladder = IsLadder( type );
			int count = ToInt( member["InstanceCount"] );
			var transforms = member.GetArray( "InstanceTransforms" );
			var variations = member.GetArray( "InstanceObjectVariation" );
			if ( mesh is null ) { Count( "static model group member without mesh" ); continue; }
			// Each instance's object variation, by its asset's name hash.
			void Add( Matrix transform, int i )
			{
				var outer = _variation;
				if ( i < variations.Count && unchecked((uint)ToInt( variations[i] )) is not 0 and var own ) _variation = own;
				AddMesh( mesh, transform, breakable: breakable( index, i ), destructible: destructible, ladder: ladder, structure: structure, fixture: fixture );
				_variation = outer;
			}

			if ( transforms.Count > 0 )
			{
				for ( int i = 0; i < transforms.Count; i++ )
					if ( Deref( transforms[i] ) is { } lt ) Add( ToMatrix( lt ) * parent, i );
				continue;
			}

			// Colliding members' placements are in the group's havok shape.
			var range = member.GetObject( "PhysicsPartRange" );
			int first = range is null ? -1 : ToInt( range["First"] );
			int per = ToInt( member["PhysicsPartCountPerInstance"] );
			if ( first < 0 || per <= 0 ) { Count( "static model group member without placements" ); continue; }

			parts ??= ReadHavokInstances( group, alone: members.Where( m => m is not null && m.GetArray( "InstanceTransforms" ).Count == 0 ).Sum( m => ToInt( m["InstanceCount"] ) ) == 1 );
			for ( int i = 0; i < count; i++ )
				if ( parts.TryGetValue( first + i * per, out var m ) ) Add( m * parent, i );
				else Count( "static model group instance missing from havok" );
		}
	}

	Dictionary<int, Matrix> ReadHavokInstances( EbxObject group, bool alone )
	{
		var result = new Dictionary<int, Matrix>();
		var asset = HavokAssetOf( group );
		if ( asset?["Name"] is not string name || !_db.Res.TryGetValue( name, out var res ) )
		{
			Warnings.Add( $"no havok asset for the static model group ({asset?["Name"]})" );
			return result;
		}

		var data = _db.GetResData( res );
		int start = FindInstanceArray( data );
		if ( start >= 0 )
		{
			for ( int o = start; o + 64 <= data.Length && IsInstance( data, o ); o += 64 )
			{
				uint user = BitConverter.ToUInt32( data, o + 60 );
				var t = new Vector3( F( data, o ), F( data, o + 4 ), F( data, o + 8 ) );
				var q = new Rotation( F( data, o + 16 ), F( data, o + 20 ), F( data, o + 24 ), F( data, o + 28 ) );
				var s = new Vector3( F( data, o + 32 ), F( data, o + 36 ), F( data, o + 40 ) );
				result.TryAdd( (int)(user & 0xFFFFFF), Matrix.CreateScale( s ) * Matrix.CreateRotation( q ) * Matrix.CreateTranslation( t ) );
			}
			return result;
		}

		start = FindCompoundInstanceArray( data, alone );
		if ( start < 0 ) { Warnings.Add( $"no instance array in {name}" ); return result; }
		int previous = -1;
		for ( int o = start; IsCompoundInstance( data, o ) && CompoundPart( data, o ) > previous; o += 128 )
		{
			previous = CompoundPart( data, o );
			var s = new Vector3( F( data, o + 64 ), F( data, o + 68 ), F( data, o + 72 ) );
			result.TryAdd( previous, new Matrix(
				F( data, o ) * s.x, F( data, o + 4 ) * s.x, F( data, o + 8 ) * s.x, 0,
				F( data, o + 16 ) * s.y, F( data, o + 20 ) * s.y, F( data, o + 24 ) * s.y, 0,
				F( data, o + 32 ) * s.z, F( data, o + 36 ) * s.z, F( data, o + 40 ) * s.z, 0,
				F( data, o + 48 ), F( data, o + 52 ), F( data, o + 56 ), 1 ) );
		}
		return result;
	}

	// The group's havok asset: on its physics data, or on the rigid bodies of a physics component.
	static EbxObject HavokAssetOf( EbxObject group ) =>
		group.GetObject( "PhysicsData" )?.GetObject( "Asset" )
		?? group.GetArray( "Components" ).Select( Deref ).Where( c => c is not null )
			.SelectMany( c => c.GetArray( "PhysicsBodies" ).Select( Deref ) )
			.Select( body => body?.GetObject( "Asset" ) ).FirstOrDefault( a => a?["Name"] is string );

	// The other instance layout, 128 bytes each: the rotation's axes (x, y, z; each padded to 16 bytes), the translation, the
	// scale, then the instance's first physics part in the low 16 bits of the word at 84. The array starts at part 0, followed
	// by the part after it unless the group has the one instance alone.
	static int FindCompoundInstanceArray( byte[] data, bool alone )
	{
		for ( int o = 0; o + 128 <= data.Length; o += 16 )
			if ( IsCompoundInstance( data, o ) && CompoundPart( data, o ) == 0
				&& (alone || IsCompoundInstance( data, o + 128 ) && CompoundPart( data, o + 128 ) > 0) )
				return o;
		return -1;
	}

	static int CompoundPart( byte[] data, int o ) => (int)(BitConverter.ToUInt32( data, o + 84 ) & 0xFFFF);

	static bool IsCompoundInstance( byte[] data, int o )
	{
		if ( o + 128 > data.Length ) return false;
		for ( int axis = 0; axis < 48; axis += 16 )
		{
			float x = F( data, o + axis ), y = F( data, o + axis + 4 ), z = F( data, o + axis + 8 );
			if ( MathF.Abs( x * x + y * y + z * z - 1 ) > 2e-3f ) return false;
		}
		// A mirrored instance's scale is negative along an axis.
		float sx = MathF.Abs( F( data, o + 64 ) ), sy = MathF.Abs( F( data, o + 68 ) ), sz = MathF.Abs( F( data, o + 72 ) );
		return sx > 1e-3f && sy > 1e-3f && sz > 1e-3f && sx < 1000 && sy < 1000 && sz < 1000 && float.IsFinite( F( data, o + 48 ) );
	}

	// The instance array starts with part 0, followed by the part after it.
	static int FindInstanceArray( byte[] data )
	{
		for ( int o = 0; o + 128 <= data.Length; o += 16 )
		{
			if ( !IsInstance( data, o ) ) continue;
			uint user = BitConverter.ToUInt32( data, o + 60 );
			if ( (user & 0xFFFFFF) != 0 || (user >> 24) == 0 ) continue;
			if ( IsInstance( data, o + 64 ) && (BitConverter.ToUInt32( data, o + 124 ) & 0xFFFFFF) == (user >> 24) ) return o;
		}
		return -1;
	}

	// A plausible hkQsTransform: a unit quaternion and a positive scale.
	static bool IsInstance( byte[] data, int o )
	{
		float x = F( data, o + 16 ), y = F( data, o + 20 ), z = F( data, o + 24 ), w = F( data, o + 28 );
		if ( MathF.Abs( x * x + y * y + z * z + w * w - 1 ) > 1e-3f ) return false;
		float sx = F( data, o + 32 ), sy = F( data, o + 36 ), sz = F( data, o + 40 );
		return sx > 1e-3f && sy > 1e-3f && sz > 1e-3f && sx < 1000 && sy < 1000 && sz < 1000 && float.IsFinite( F( data, o ) );
	}

	static float F( byte[] data, int o ) => BitConverter.ToSingle( data, o );

	string MeshName( object value )
	{
		if ( value is not EbxPointer { External: { } import } ) return null;
		var name = _db.ResolveFileGuid( import.FileGuid, "" );
		return name is not null && _db.Res.ContainsKey( name ) ? name : null;
	}

	readonly Dictionary<Guid, EbxPartition> _partitions = new();

	EbxPartition Resolve( object value )
	{
		if ( value is not EbxPointer { External: { } import } ) return null;
		if ( _partitions.TryGetValue( import.FileGuid, out var cached ) ) return cached;
		var name = _db.ResolveFileGuid( import.FileGuid, "" );
		EbxPartition partition = null;
		try { if ( name is not null ) partition = _db.GetPartition( name ); }
		catch ( Exception e ) { Warnings.Add( $"couldn't read {name}: {e.Message}" ); }
		_partitions[import.FileGuid] = partition;
		return partition;
	}

	string GameModeOf( string partition )
	{
		var prefix = _db.Conventions.GameModeAssetRoot;
		if ( string.IsNullOrEmpty( prefix ) || partition is null || !partition.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) ) return null;
		int end = partition.IndexOf( '/', prefix.Length );
		return end < 0 ? null : partition[prefix.Length..end].ToLowerInvariant();
	}

	// Adds a placed light, unless it's hidden or gives no direct light.
	void ReadLight( EbxObject o, Matrix at )
	{
		if ( IsLamp( o ) ) { ReadLamp( o, at ); return; }
		if ( !o.Get( "Visible", true ) || !o.Get( "DirectLightEnable", true ) ) return;
		var color = o.GetObject( "Color" ) is { } c ? new Vector3( c.Get( "x", 1f ), c.Get( "y", 1f ), c.Get( "z", 1f ) ) : Vector3.One;
		color *= o.Get( "Intensity", 1f );
		float radius = o.Get( "Radius", 1f );
		if ( radius <= 0 || MathF.Max( color.x, MathF.Max( color.y, color.z ) ) <= 0 ) return;
		bool spot = o.Type == "SpotLightEntityData";
		Lights.Add( new LevelLight( at, color, radius, spot,
			spot ? o.Get( "ConeOuterAngle", 90f ) : 0, spot ? o.Get( "ConeInnerAngle", 0f ) : 0,
			spot && o.Get( "CastShadowsEnable", false ), o.Get( "SpecularEnable", true ), _enabledSwitch, _mover ) );
	}

	static Matrix Transform( EbxObject o ) => o.GetObject( "BlueprintTransform" ) is { } lt ? ToMatrix( lt ) : Matrix.Identity;

	static Matrix ToMatrix( EbxObject lt )
	{
		var t = Resources.BoneTransform.From( lt );
		return new Matrix(
			t.Right.x, t.Right.y, t.Right.z, 0,
			t.Up.x, t.Up.y, t.Up.z, 0,
			t.Forward.x, t.Forward.y, t.Forward.z, 0,
			t.Translation.x, t.Translation.y, t.Translation.z, 1 );
	}

	static int ToInt( object value ) => value switch
	{
		int i => i,
		uint u => unchecked((int)u),
		short s => s,
		ushort us => us,
		long l => (int)l,
		_ => 0,
	};

	// Places a mesh, unless the game draws it with an effect shader (fx/).
	void AddMesh( string mesh, Matrix transform, int explosive = -1, int breakable = -1, int destructible = -1, bool loose = false, bool ladder = false,
		int structure = -1, int[] fixture = null )
	{
		if ( mesh.StartsWith( "fx/", StringComparison.OrdinalIgnoreCase ) || mesh.Contains( "/fx/", StringComparison.OrdinalIgnoreCase )
			|| mesh.StartsWith( "levels/frontend/", StringComparison.OrdinalIgnoreCase )
			|| mesh.Contains( "windplane", StringComparison.OrdinalIgnoreCase ) || DrawnAsEffect( mesh ) )
		{
			Count( "effect or menu mesh" );
			return;
		}
		// One the logic breaks stays whole until then.
		if ( breakable >= 0 ) destructible = structure = -1;
		Meshes.Add( new LevelMesh( mesh, transform, _mover, explosive, _enabledSwitch, _visibleSwitch, breakable, _animation, _shaderValues, destructible, loose, _variation, ladder, structure, fixture ) );
	}

	readonly Dictionary<string, bool> _drawnAsEffect = new( StringComparer.OrdinalIgnoreCase );

	// Whether every material of a mesh is drawn by an effect shader. The mesh particles' copy of the ordinary prop shader doesn't count.
	bool DrawnAsEffect( string mesh )
	{
		if ( _drawnAsEffect.TryGetValue( mesh, out var known ) ) return known;
		string[] graphs;
		try { graphs = Resources.GlassShaders.GraphsOf( _db, mesh ); }
		catch { graphs = Array.Empty<string>(); }
		return _drawnAsEffect[mesh] = graphs.Length > 0 && graphs.All( g => g is not null && g.StartsWith( "fx/", StringComparison.OrdinalIgnoreCase )
			&& !g.Contains( "proppreset", StringComparison.OrdinalIgnoreCase ) );
	}

	void Count( string type ) => Skipped[type] = Skipped.GetValueOrDefault( type ) + 1;

	static EbxObject Deref( object value ) => value switch
	{
		EbxObject o => o,
		EbxPointer { Internal: { } i } => i,
		_ => null,
	};
}
