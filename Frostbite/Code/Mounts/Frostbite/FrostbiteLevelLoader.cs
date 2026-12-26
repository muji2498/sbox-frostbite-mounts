using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Levels;
using Frostbite.Resources;

namespace FrostbiteMounts;

/// <summary>
/// A Frostbite level as a scene, read for one of its game modes. The level's own scene is read for the game's preferred
/// mode; each mode is a scene below it (<c>{level}.scene/{mode}.scene</c>), unlisted so the map list shows each level once.
/// </summary>
sealed partial class FrostbiteLevelLoader( string levelName, string gameMode = null, string timeOfDay = null ) : Sandbox.Mounting.SceneLoader<FrostbiteGameMount>
{
	GameConventions Conventions => Host.Database?.Conventions ?? GameConventions.Default;

	/// <summary>The scene that reads a level for a game mode and time of day, null for the level's own.</summary>
	internal static string ScenePath( string mount, string levelName, string gameMode, string timeOfDay = null )
	{
		var suffix = (gameMode, timeOfDay) switch
		{
			(null, null) => "",
			(not null, null) => $"/{gameMode}.scene",
			(null, not null) => $"/~{timeOfDay}.scene",
			(not null, not null) => $"/{gameMode}~{timeOfDay}.scene",
		};
		return $"mount://{mount}/{levelName}.scene{suffix}";
	}

	// What this build registers its parts under: a level's modes and times are built apart, and each keeps its own.
	string LevelKey => (gameMode, timeOfDay) switch
	{
		(null, null) => $"{Host.Ident}:{levelName}",
		(not null, null) => $"{Host.Ident}:{levelName}|{gameMode}",
		(null, not null) => $"{Host.Ident}:{levelName}~{timeOfDay}",
		(not null, not null) => $"{Host.Ident}:{levelName}|{gameMode}~{timeOfDay}",
	};

	protected override Sandbox.Mounting.ResourceLoader ResolveChild( string name, out Sandbox.Mounting.ResourceType type )
	{
		type = Sandbox.Mounting.ResourceType.Scene;
		if ( gameMode is not null || timeOfDay is not null || !name.EndsWith( ".scene", StringComparison.OrdinalIgnoreCase ) || Host.Database is not { } db ) return null;
		var stem = name[..^".scene".Length];
		int tilde = stem.IndexOf( '~' );
		string modeName = tilde >= 0 ? stem[..tilde] : stem;
		string timeName = tilde >= 0 ? stem[(tilde + 1)..] : null;
		var mode = modeName.Length > 0 ? LevelReader.GameModes( db, levelName ).FirstOrDefault( m => m.Equals( modeName, StringComparison.OrdinalIgnoreCase ) ) : null;
		var time = timeName is { Length: > 0 } ? LevelReader.TimesOfDay( db, levelName ).FirstOrDefault( t => t.Equals( timeName, StringComparison.OrdinalIgnoreCase ) ) : null;
		if ( (modeName.Length > 0 && mode is null) || (timeName is not null && time is null) || (mode is null && time is null) ) return null;
		return new FrostbiteLevelLoader( levelName, mode, time );
	}

	LevelDescription _description;
	bool _described;

	LevelDescription Description
	{
		get
		{
			if ( !_described && Host.Database is { } db )
			{
				_described = true;
				try { _description = LevelReader.Describe( db, levelName ); }
				catch ( Exception e ) { Log.Trace( $"{Host.Title} {levelName}: no description: {e.Message}" ); }
			}
			return _description;
		}
	}

	public override string Title => (Localization.TitleCase( Host.Text?[Description?.NameId] ) ?? Host.LevelTitle( levelName ))
		+ (gameMode is null ? "" : $" ({gameMode})");

	protected override Texture GetThumbnail()
	{
		foreach ( var candidate in Host.LevelThumbnails( levelName, Description ) )
			if ( Host.LoadTexture( candidate ) is { } texture ) return texture;
		return base.GetThumbnail();
	}

	protected override void BuildScene()
	{
		var db = Host.Database ?? throw new InvalidOperationException( $"{Host.Title} isn't mounted" );
		FrostbiteEffect.ClearCaches();
		if ( SourceOf( Host, LevelKey ) is { } last ) last.TakeReads()?.Dispose();

		var kept = db.KeepReads( levelName );
		Source streams = null;
		try { streams = Build( db ); }
		finally { if ( streams is null ) kept.Dispose(); }
		// The level goes on being read as it's played.
		streams?.LeaveReads( kept );
	}

	// Gives what the rest of the level comes from if there's more of it to come.
	Source Build( AssetDatabase db )
	{
		var timer = new Timings();
		db.RunOnWorker( () => db.Formats.Materials.LoadShaders( db, levelName ) );
		var level = LevelReader.Read( db, levelName, gameMode, timeOfDay );
		timer.Mark( "read" );
		foreach ( var warning in level.Warnings )
			Log.Warning( $"{Host.Title} {levelName}: {warning}" );

		// The textures of meshes whose materials are compiled shaders, before any mesh loads.
		db.Formats.Materials.LoadShaders( db, levelName );
		timer.Mark( "shaders" );

		// Played, only what stands around one of its spawn points is placed here: the rest comes in as they play.
		var extents = ExtentsOf( db, level );
		var starts = level.PlayerSpawns.Select( ToTransform ).ToList();
		Vector3? start = starts.Count > 0 ? Game.Random.FromList( starts ).Position : null;
		var first = Game.IsPlaying && start is { } from ? AtStart( level, extents, from ) : null;
		bool IsFirst( LevelMesh mesh ) => first?.Contains( mesh.Mesh ) != false;
		var source = Sources[LevelKey] = new Source( this, level, extents );
		timer.Mark( "layout" );

		// The sky and the terrain are read, and the meshes' buffers and textures decoded, on worker threads while the meshes load.
		var environment = level.Environment;
		if ( environment is not null ) db.RunOnWorker( () => FrostbiteSkyLight.ReadAhead( Host, environment ) );
		using var skyAhead = db.ReadTexturesAhead( new[] { environment?.PanoramicTexture, environment?.PanoramicAlphaTexture, environment?.SkyGradientTexture }
			.Where( texture => texture is not null && !Host.HasLoaded( texture ) ).Distinct().ToList(), db.AheadBudget );
		if ( level.Terrain is not null ) FrostbiteTerrainLoader.ReadAhead( Host, levelName, db, level.Terrain );
		using var ahead = db.ReadAhead( level.Meshes.Where( IsFirst ).Select( m => m.Mesh ).Distinct().ToList(), Host.HasLoaded, db.AheadBudget );

		var root = new GameObject( true, FileName( levelName ) );
		var navMesh = root.Components.Create<FrostbiteNavMeshDefer>();
		if ( level.AvailableGameModes.Count > 0 )
		{
			var modeMenu = root.Components.Create<FrostbiteGameModeMenu>();
			modeMenu.Mount = Host.Ident;
			modeMenu.Level = levelName;
			modeMenu.Modes = level.AvailableGameModes.ToList();
			modeMenu.Current = level.GameMode;
		}
		if ( level.AvailableTimes.Count > 1 )
		{
			var timeMenu = root.Components.Create<FrostbiteTimeMenu>();
			timeMenu.Mount = Host.Ident;
			timeMenu.Level = levelName;
			timeMenu.Mode = level.GameMode;
			timeMenu.Times = level.AvailableTimes.ToList();
			timeMenu.Current = level.TimeOfDay;
		}
		AddMinimap( root, db, level );
		if ( level.Movie is { } movie )
		{
			var player = root.Components.Create<FrostbiteMovie>();
			player.Mount = Host.Ident;
			player.Movie = movie.Name;
			player.Loops = movie.Loops;
		}
		root.Components.Create<FrostbiteLods>();
		var programs = root.Components.Create<FrostbiteShaderPrograms>();
		programs.Mount = Host.Ident;
		programs.Luminance = level.Environment?.LuminanceToScene ?? 1;
		if ( level.Logic.Count > 0 )
		{
			var logic = root.Components.Create<FrostbiteLogic>();
			logic.Key = LevelKey;
			logic.Mount = Host.Ident;
			FrostbiteLogic.Register( logic.Key, level, sound => $"mount://{Host.Ident}/{FrostbiteAmbienceLoader.OncePath( sound )}" );

			root.Components.Create<FrostbiteEventMenu>().EventsTitle = Conventions.LevelEventsTitle;
		}
		var bakeArea = starts.Count > 0 ? BBox.FromPoints( starts.Select( s => s.Position ) ).Grow( 2000 ) : default;
		var lightmap = root.Components.Create<FrostbiteLightmap>();
		lightmap.Manifest = $"{FrostbiteLightmap.FolderOf( Host.Ident, levelName, gameMode )}/bake.json";
		lightmap.Area = bakeArea;
		root.Components.Create<FrostbiteSkyOcclusion>().Area = bakeArea;
		navMesh.Area = bakeArea;
		FrostbiteIndirectLight indirect = null;
		if ( Conventions.LiveIndirectLight )
		{
			// With neither sun nor lamps there's nothing to bounce, and rooms would go black: the flat ambient light stays.
			if ( level.Lights.Count > 0 || level.Environment is not { SunColor.IsNearZeroLength: true } )
			{
				indirect = root.Components.Create<FrostbiteIndirectLight>();
				indirect.Area = bakeArea;
				indirect.Sunless = level.Environment is not { SunColor.IsNearZeroLength: false };
			}
		}
		else
		{
			var probes = root.Components.Create<FrostbiteBounceProbes>();
			probes.Area = bakeArea;
			probes.Key = LevelKey;
			probes.Luminance = level.Environment?.LuminanceToScene ?? 1;
			FrostbiteBounceProbes.Register( LevelKey, level );
			probes.SkyRows = FrostbiteSkyLight.RowsOf( Host, environment )?.ToList();
		}

		var lightmaps = AddBakedLight( root, level );
		// Each mesh has its place among the lightmapped before play starts, whenever it comes in.
		foreach ( var mesh in level.Meshes ) lightmaps?.Reserve( mesh );
		timer.Mark( "baked light" );

		FrostbiteDestructible.Register( LevelKey, level.Destructibles );
		FrostbiteStructure.Register( LevelKey, level.Structures );
		var movers = AddMovers( root, level );
		var doors = AddDoors( root, level, movers );
		AddAutomaticDoors( root, level, movers );
		AddButtons( root, level );
		AddCapturePoints( root, level, movers, levelName );
		var colliders = root.Components.Create<FrostbiteColliders>();
		var wind = root.Components.Create<FrostbiteWind>();
		wind.Direction = level.Environment?.WindDirection ?? 0;
		wind.Strength = level.Environment?.WindStrength ?? 0;

		var placement = new Placement
		{
			Root = root,
			Level = level,
			PlayArea = new PlayArea( LevelCombatAreas.Read( db, levelName ) ),
			BakeArea = bakeArea,
			Poses = movers,
			Doors = doors,
			Colliders = colliders,
			Lightmaps = lightmaps,
		};
		var waiting = Enumerable.Range( 0, level.Meshes.Count ).Where( i => IsFirst( level.Meshes[i] ) ).GroupBy( i => level.Meshes[i].Mesh ).ToDictionary( g => g.Key, g => g.ToList() );
		while ( waiting.Count > 0 )
		{
			var name = ahead.Take() ?? waiting.Keys.First();
			if ( !waiting.Remove( name, out var indexes ) || LoadMesh( placement, name ) is not { } model ) continue;
			var parent = FolderFor( placement, name );
			foreach ( int index in indexes ) PlaceMesh( placement, index, model, parent );
		}
		FrostbiteModelLoader.Keep( Host.Ident, null );
		Log.Info( $"{Host.Title} {levelName} meshes: {LoadProfile.Take()}" );
		if ( placement.PlayArea.Known ) Log.Info( $"{Host.Title} {levelName}: {placement.Unplayed} meshes outside the play area ({placement.PlayArea.Count} combat areas) left without colliders" );

		FrostbiteStreaming streaming = null;
		if ( first is not null )
		{
			streaming = root.Components.Create<FrostbiteStreaming>();
			streaming.Mount = Host.Ident;
			streaming.Level = levelName;
			streaming.Mode = gameMode;
			streaming.Key = LevelKey;
			streaming.Start = start.Value;
			streaming.Later = Enumerable.Range( 0, level.Meshes.Count ).Where( i => !IsFirst( level.Meshes[i] ) ).ToList();
		}
		else foreach ( var _ in ReadyBuildings( root, level, true ) ) { }
		timer.Mark( "meshes" );

		var spawns = new GameObject( root, true, "Spawn Points" );
		int spawnCount = 0;
		foreach ( var t in starts )
		{
			// Nobody starts where the level is still to come in.
			bool there = streaming is null || t.Position.Distance( start.Value ) <= StartReach;
			var go = new GameObject( spawns, there, "Spawn" );
			if ( !there ) streaming.Spawns.Add( go );
			go.WorldPosition = t.Position + Vector3.Up * 8;
			go.WorldRotation = Rotation.FromYaw( t.Rotation.Yaw() );
			go.AddComponent<SpawnPoint>();
			spawnCount++;
		}

		bool terrain = false;
		if ( level.Terrain is not null )
		{
			FrostbiteTerrainLoader.Known[(Host.Ident, levelName)] = level.Terrain;
			var model = Model.Load( $"mount://{Host.Ident}/{FrostbiteTerrainLoader.NameOf( levelName )}.vmdl" );
			if ( model is { IsError: false } )
			{
				var go = new GameObject( root, true, "Terrain" );
				go.AddComponent<ModelRenderer>().Model = model;
				var collider = go.Components.Create<ModelCollider>( false );
				collider.Static = true;
				colliders.First.Add( collider );
				terrain = true;
			}
			if ( db.Formats.TerrainDecals is not null && Model.Load( $"mount://{Host.Ident}/{FrostbiteTerrainDecalLoader.NameOf( levelName )}.vmdl" ) is { IsError: false } decals )
			{
				var renderer = new GameObject( root, true, "Terrain Decals" ).AddComponent<ModelRenderer>();
				renderer.Model = decals;
				renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			}
			timer.Mark( "terrain" );
			if ( FrostbiteGroundCover.Prepare( Host, levelName ) )
			{
				var cover = new GameObject( root, true, "Ground Cover" ).AddComponent<FrostbiteGroundCover>();
				cover.Mount = Host.Ident;
				cover.Level = levelName;
			}
			timer.Mark( "ground cover" );
		}

		AddAmbience( root, level );
		timer.Mark( "sound" );
		var skyLight = environment is null ? null : FrostbiteSkyLight.Of( Host, environment );
		if ( indirect is not null && skyLight is not null )
		{
			indirect.Sky = skyLight.Rows.ToList();
			indirect.Ground = skyLight.Ground;
		}
		AddLighting( root, environment, skyLight );
		AddLights( root, level, movers );
		if ( level.Fades.Count > 0 && root.Components.Get<FrostbiteLogic>() is not null || level.Interiors.Count > 0 )
		{
			var key = LevelKey;
			FrostbiteWeather.Register( key, level );
			var weather = root.Components.Create<FrostbiteWeather>();
			weather.Mount = Host.Ident;
			weather.Key = key;
		}
		AddEffects( root, level );
		AddWater( root, level );
		Log.Info( $"{Host.Title}: built {levelName}" + (level.GameMode is null ? "" : $" for {level.GameMode}") + $" - {placement.Placed} meshes, {placement.Ladders} ladders, {spawnCount} spawn points" + (terrain ? ", terrain" : "") + (streaming is { Later.Count: > 0 } ? $", {streaming.Later.Count} meshes to come" : "") + (placement.Missing > 0 ? $", {placement.Missing} models failed to load" : "") + $" ({timer})" );
		return streaming is null ? null : source;
	}

	// The parts of prefabs that sequences move, each a FrostbiteMover where its prefab stands.
	GameObject[] AddMovers( GameObject root, LevelReader level )
	{
		if ( level.Movers.Count == 0 ) return Array.Empty<GameObject>();
		var folder = new GameObject( root, true, "Moving Parts" );
		var poses = new GameObject[level.Movers.Count];
		for ( int i = 0; i < poses.Length; i++ )
		{
			var data = level.Movers[i];
			// Movers come after what carries them.
			var go = new GameObject( data.On >= 0 ? poses[data.On] : folder, true, data.Shootable ? "Target" : data.Name is { } name ? FileName( name ) : "Moving Part" );
			go.WorldTransform = ToTransform( data.Parent );
			var pose = new GameObject( go, true, "Pose" );
			pose.LocalTransform = ToTransform( data.Start );
			var mover = go.AddComponent<FrostbiteMover>();
			mover.Pose = pose;
			mover.Shootable = data.Shootable;
			mover.Key = MoverKey( i );
			if ( data.EngineSound is { } engine ) mover.EngineSound = $"mount://{Host.Ident}/{FrostbiteAmbienceLoader.PathOf( engine, true )}";
			mover.Clips = data.Clips.Select( FrostbiteMover.Clip.From ).ToList();
			poses[i] = pose;
		}
		return poses;
	}

	// The logic's prompts that set something off and that the game names, each pressable where the game shows it.
	void AddButtons( GameObject root, LevelReader level )
	{
		var used = level.LogicEdges.Select( e => e.From ).ToHashSet();
		GameObject folder = null;
		for ( int i = 0; i < level.Logic.Count; i++ )
		{
			if ( level.Logic[i] is not { Kind: Frostbite.Levels.LevelLogicKind.Interaction, Asset.Length: > 0 } node || !used.Contains( i ) ) continue;
			folder ??= new GameObject( root, true, "Buttons" );
			var go = new GameObject( folder, true, "Button" );
			go.WorldPosition = FrostbiteModelLoader.ConvertPosition( node.Position );
			go.AddComponent<SphereCollider>().Radius = 4;
			var button = go.AddComponent<FrostbiteLogicButton>();
			button.Node = i;
			if ( Localization.TitleCase( Host.Text?[node.Asset] ) is { Length: > 0 } text ) button.Text = text;
		}
	}

	// One mode's flags (the mode the level was read for, else the game's preferred mode), each linked to the flag nearest its pole.
	// Where the flags are filed under the level's modes, a mode without flags of its own has none.
	void AddCapturePoints( GameObject root, LevelReader level, GameObject[] poses, string levelName )
	{
		if ( level.CapturePoints.Count == 0 ) return;
		var modes = level.CapturePoints.Select( p => p.GameMode ).Distinct().ToList();
		string mode;
		bool filedByMode = modes.Any( m => level.AvailableGameModes.Contains( m, StringComparer.OrdinalIgnoreCase ) );
		if ( level.GameMode is { } read && filedByMode )
		{
			mode = modes.FirstOrDefault( m => string.Equals( m, read, StringComparison.OrdinalIgnoreCase ) );
			if ( mode is null ) return;
		}
		else mode = Conventions.PreferredGameModes
			.Select( preferred => modes.FirstOrDefault( m => string.Equals( m, preferred, StringComparison.OrdinalIgnoreCase ) ) )
			.FirstOrDefault( m => m is not null ) ?? modes[0];
		var flags = level.Meshes.Where( m => m.Mover >= 0 && GameConventions.Mentions( m.Mesh, Conventions.CaptureFlagMeshWords ) )
			.Select( m => (Mover: poses[m.Mover].Parent.Components.Get<FrostbiteMover>(), At: FrostbiteModelLoader.ConvertPosition( m.Transform.Translation )) )
			.Where( f => f.Mover.IsValid() ).ToList();
		var textures = level.FlagTextures.Select( t => t is null ? null : $"mount://{Host.Ident}/{t}.vtex" ).ToList();
		var factionNames = Conventions.FactionNames.ToList();

		var folder = new GameObject( root, true, "Capture Points" );
		root.Components.Create<FrostbiteFlagMenu>();
		int index = 0;
		foreach ( var data in level.CapturePoints.Where( p => p.GameMode == mode ).OrderBy( p => p.Label ) )
		{
			var go = new GameObject( folder, true, $"Flag {data.Label}" );
			go.WorldPosition = FrostbiteModelLoader.ConvertPosition( data.Transform.Translation );
			var point = go.AddComponent<FrostbiteCapturePoint>();
			point.Key = LevelKey;
			point.Index = index++;
			point.Label = data.Label;
			point.GameMode = data.GameMode;
			point.Area = data.Area.Select( FrostbiteModelLoader.ConvertPosition ).ToList();
			point.AreaHeight = data.AreaHeight * FrostbiteModelLoader.Scale;
			if ( data.Radius > 0 ) point.Radius = data.Radius * FrostbiteModelLoader.Scale;
			point.InitialTeam = data.InitialTeam;
			point.TimeToGetControl = data.TimeToGetControl;
			point.TimeToLoseControl = data.TimeToLoseControl;
			point.ReturnMultiplier = data.ReturnMultiplier;
			point.MinPlayers = data.MinPlayers;
			point.MaxMultiplier = data.MaxMultiplier;
			point.AddedMultiplierPerPlayer = data.AddedMultiplierPerPlayer;
			point.Factions = level.TeamFactions.ToList();
			point.FactionNames = factionNames;
			point.FlagTextures = textures;
			var nearest = flags.OrderBy( f => f.At.Distance( go.WorldPosition ) ).FirstOrDefault();
			if ( nearest.Mover is not null && nearest.At.Distance( go.WorldPosition ) < 20 * FrostbiteModelLoader.Scale ) point.Flag = nearest.Mover;
		}
	}

	FrostbiteDoor[] AddDoors( GameObject root, LevelReader level, GameObject[] poses )
	{
		if ( level.Doors.Count == 0 ) return Array.Empty<FrostbiteDoor>();
		var folder = new GameObject( root, true, "Doors" );
		string Sound( string sound ) => sound is null ? null : $"mount://{Host.Ident}/{FrostbiteAmbienceLoader.OncePath( sound )}";
		var doors = new FrostbiteDoor[level.Doors.Count];
		for ( int i = 0; i < doors.Length; i++ )
		{
			var data = level.Doors[i];
			var go = new GameObject( folder, true, "Door" );
			go.WorldPosition = FrostbiteModelLoader.ConvertPosition( data.Handle );
			var door = go.AddComponent<FrostbiteDoor>();
			door.Key = DoorKey( i );
			door.Open = data.StartsOpen;
			door.OpenSound = Sound( data.OpenSound );
			door.CloseSound = Sound( data.CloseSound );
			door.Sound = Sound( data.Sound );
			door.Leaves = level.Movers.Select( ( m, index ) => (m, index) ).Where( x => x.m.Door == i )
				.Select( x => poses[x.index].Parent.Components.Get<FrostbiteMover>() ).ToList();
			doors[i] = door;
		}
		return doors;
	}

	void AddAutomaticDoors( GameObject root, LevelReader level, GameObject[] poses )
	{
		if ( level.AutomaticDoors.Count == 0 ) return;
		var folder = new GameObject( root, true, "Automatic Doors" );
		string Sound( LevelAutomaticDoor door, string sound, string on ) => sound is null ? null
			: $"mount://{Host.Ident}/{(door.SoundEvents ? FrostbiteAmbienceLoader.EventPath( sound, on ) : FrostbiteAmbienceLoader.OncePath( sound ))}";
		var leaves = level.Movers.Select( ( m, index ) => (m, index) ).Where( x => x.m.Automatic >= 0 ).ToLookup( x => x.m.Automatic );
		for ( int i = 0; i < level.AutomaticDoors.Count; i++ )
		{
			if ( !leaves[i].Any() ) continue;
			var data = level.AutomaticDoors[i];
			var go = new GameObject( data.Mover >= 0 ? poses[data.Mover] : folder, true, "Automatic Door" );
			go.WorldTransform = ToTransform( data.Boxes[0].World ).WithScale( 1 );
			var door = go.AddComponent<FrostbiteAutomaticDoor>();
			door.Boxes = data.Boxes.Select( b => new FrostbiteAutomaticDoor.Box
			{
				Place = go.WorldTransform.ToLocal( ToTransform( b.World ).WithScale( 1 ) ),
				// Local X/Y/Z are Frostbite's forward/right/up.
				HalfSize = new Vector3( b.Extents.z, b.Extents.x, b.Extents.y ) * FrostbiteModelLoader.Scale,
				Team = b.Team,
			} ).ToList();
			door.Length = leaves[i].Max( x => x.m.Clips[0].Length );
			door.CloseDelay = data.CloseDelay;
			door.Cycles = data.Cycles;
			door.OpenSound = Sound( data, data.OpenSound, "Open" );
			door.CloseSound = Sound( data, data.CloseSound, "Close" );
			door.Leaves = leaves[i].Select( x => poses[x.index].Parent.Components.Get<FrostbiteMover>() ).ToList();
		}
	}

	// A small model with health left without shapes (its hull failed to build) collides with a box of its bounds, as a prop does.
	// Any other model without shapes has none on purpose: a shadow shell's box would seal the rooms beneath it, a window's
	// panes collide on their own, and foliage's leaves are walked through. What the game has things pass through collides with nothing, whatever its model has.
	// Built disabled where it's given what turns it on later.
	void AddCollider( GameObject go, Model model, string mesh, bool isStatic, FrostbiteColliders later = null )
	{
		if ( Host.Database is not { } db || db.Formats.Collision?.IsPassedThrough( db, mesh ) == true ) return;
		if ( (model.Physics?.Parts?.Sum( p => p.Hulls.Count() + p.Meshes.Count() + p.Spheres.Count() + p.Capsules.Count() ) ?? 0) > 0 )
		{
			var collider = go.Components.Create<ModelCollider>( later is null );
			collider.Static = isStatic;
			later?.Add( collider );
			return;
		}
		if ( Frostbite.Resources.MeshWiggle.Of( db, mesh ) is not null || FrostbiteGlass.Panes.ContainsKey( (Host.Ident, mesh) ) ) return;
		var size = model.Bounds.Transform( go.WorldTransform ).Size;
		if ( MathF.Max( size.x, MathF.Max( size.y, size.z ) ) > FrostbiteProps.LargestProp
			|| !Frostbite.Levels.DamageParts.HasHealth( db, mesh ) )
			return;
		var box = go.Components.Create<BoxCollider>( later is null );
		box.Scale = model.Bounds.Size;
		box.Center = model.Bounds.Center;
		box.Static = isStatic;
		later?.Add( box );
	}

	// How far in front of and behind a ladder a player can be and still climb it (about a player's radius), and how far
	// its trigger stands above the top rung, so feet clear the landing before the climb ends.
	const float LadderReach = 16, LadderClearance = 16;

	// A trigger tagged for the player controller's ladder mode, over the ladder's model. The mode faces the climber along
	// the box's thinner horizontal axis and climbs its local up, which is the model's (Frostbite's up), so the box is
	// deepened by the reach and widened to stay wider than it is deep.
	void AddLadder( GameObject go, Model model, bool isStatic )
	{
		var bounds = model.Bounds;
		var scale = go.WorldScale;
		var size = bounds.Size * scale;
		bool facesX = size.x <= size.y;
		float depth = MathF.Min( size.x, size.y ) + LadderReach * 2;
		float width = MathF.Max( MathF.Max( size.x, size.y ), depth + 1 );
		var world = new Vector3( facesX ? depth : width, facesX ? width : depth, size.z + LadderClearance );

		var trigger = new GameObject( go, true, "Ladder" );
		trigger.Tags.Add( "ladder" );
		var box = trigger.AddComponent<BoxCollider>();
		box.IsTrigger = true;
		box.Static = isStatic;
		box.Scale = world / scale;
		box.Center = bounds.Center + new Vector3( 0, 0, LadderClearance / 2 / scale.z );
	}

	// Has health, is small enough to pick up, isn't foliage (walked through, not knocked about), and nothing in the
	// level's logic moves, switches or breaks it.
	bool IsProp( LevelMesh mesh, Model model, string name ) =>
		(mesh.Destructible >= 0 || mesh.Loose) && !mesh.Ladder && mesh.Mover < 0 && mesh.Animation < 0 && mesh.Enabled < 0 && mesh.Visible < 0
		&& mesh.Breakable < 0 && mesh.Explosive < 0 && mesh.ShaderValues is not { Length: > 0 } && !FrostbiteGlass.Panes.ContainsKey( (Host.Ident, name) )
		&& Frostbite.Resources.MeshWiggle.Of( Host.Database, name ) is null
		&& model.Bounds.Transform( ToTransform( mesh.Transform ) ).Size is var size && MathF.Max( size.x, MathF.Max( size.y, size.z ) ) <= FrostbiteProps.LargestProp;

	bool AddDestructible( GameObject go, int destructible, string mesh, uint variation, int index, bool collides, bool moves )
	{
		var prop = go.AddComponent<FrostbiteDestructible>( false );
		prop.Moves = moves;
		prop.Key = $"{LevelKey}${index}";
		prop.Mount = Host.Ident;
		prop.Mesh = mesh;
		prop.Variation = variation;
		prop.Level = LevelKey;
		prop.Index = destructible;
		prop.Collides = collides;
		prop.DamagePerHealth = Conventions.DestructibleDamagePerHealth;
		prop.WreckHoldsPieces = Conventions.WreckHoldsPieces;
		prop.Enabled = true;
		if ( prop.Build() ) return true;
		foreach ( var child in go.Children.ToList() ) child.Destroy();
		prop.Destroy();
		return false;
	}

	void AddExplosive( GameObject go, LevelExplosive data, int index )
	{
		var explosive = go.AddComponent<FrostbiteExplosive>();
		explosive.Key = $"{LevelKey}@{index}";
		explosive.Mount = Host.Ident;
		explosive.Health = MathF.Max( data.Health, 1 );
		explosive.Materials = data.Materials;
		explosive.Level = levelName;
		explosive.FuseHealth = data.FuseHealth;
		explosive.FuseMin = data.FuseMin;
		explosive.FuseMax = data.FuseMax;
		explosive.FuseEffect = data.FuseEffect;
		explosive.BlastDamage = data.BlastDamage;
		explosive.BlastRadius = data.BlastRadius * FrostbiteModelLoader.Scale;
		explosive.InnerBlastRadius = data.InnerBlastRadius * FrostbiteModelLoader.Scale;
		explosive.BlastForce = data.BlastImpulse / 1000f;
		explosive.BlastMaterial = data.BlastMaterial;
		explosive.Effect = data.Effect;
		if ( data.Sound is { } sound ) explosive.Sound = $"mount://{Host.Ident}/{FrostbiteAmbienceLoader.OncePath( sound )}";
		explosive.RespawnMin = data.RespawnMin;
		explosive.RespawnMax = data.RespawnMax;
	}

	internal static Transform ToTransform( Matrix m )
	{
		var t = new BoneTransform
		{
			Right = new Vector3( m.M11, m.M12, m.M13 ),
			Up = new Vector3( m.M21, m.M22, m.M23 ),
			Forward = new Vector3( m.M31, m.M32, m.M33 ),
			Translation = new Vector3( m.M41, m.M42, m.M43 ),
		};

		// The model's local X/Y/Z are Frostbite's forward/right/up.
		var scale = new Vector3( t.Forward.Length, t.Right.Length, t.Up.Length );
		return new Transform( FrostbiteModelLoader.ConvertPosition( t.Translation ), FrostbiteModelLoader.ConvertRotation( t ), scale );
	}

	// The level's minimap, in the game's own HUD where the game has one, with the combat areas,
	// objectives and stages of the mode the level was read for.
	void AddMinimap( GameObject root, Frostbite.AssetDatabase db, LevelReader level )
	{
		if ( Frostbite.Levels.LevelMinimap.Read( db, levelName ) is not { } minimap ) return;
		var hud = root.Components.Create<FrostbiteHud>();
		hud.Mount = Host.Ident;
		hud.RequiresWeapon = false;
		hud.ReplacedPanels = new();
		hud.MinimapTexture = minimap.Texture;
		hud.MinimapCenter = FrostbiteModelLoader.ConvertPosition( minimap.Center );
		hud.MinimapExtent = new Vector2( minimap.HalfExtents.x, minimap.HalfExtents.z ) * FrostbiteModelLoader.Scale;
		hud.MinimapRight = FrostbiteModelLoader.ConvertDirection( new Vector3( 1, 0, 0 ) );
		hud.MinimapDown = FrostbiteModelLoader.ConvertDirection( new Vector3( 0, 0, 1 ) );
		hud.MinimapNorth = minimap.WorldRotation;
		hud.MinimapAreas = level.MapAreas.Where( a => !a.Restricted )
			.Select( a => new FrostbiteMinimapArea { Team = a.Team, Stage = a.Stage, Points = a.Points.Select( FrostbiteModelLoader.ConvertPosition ).ToList() } ).ToList();
		hud.MinimapMarkers = MapMarkers( level );
		if ( !Host.ConfigureLevelHud( hud ) )
		{
			hud.Destroy();
			return;
		}
		if ( level.MapStages == 0 ) return;
		var stages = root.Components.Create<FrostbiteStageMenu>();
		stages.Key = LevelKey;
		stages.Stages = level.MapStages;
		hud.MinimapStages = stages;
	}

	// The markers the mode plays with that the game has icons for, once each.
	List<FrostbiteMinimapMarker> MapMarkers( LevelReader level )
	{
		var markers = new List<FrostbiteMinimapMarker>();
		foreach ( var marker in level.MapMarkers )
		{
			if ( Host.MapMarkerIcons( marker ) is not { } look ) continue;
			if ( !level.IsPlayed( marker ) ) continue;
			var position = FrostbiteModelLoader.ConvertPosition( marker.Transform.Translation );
			if ( markers.Any( m => m.Label == marker.Label && m.Team == look.Team && m.Stage == marker.Stage && m.Icons.SequenceEqual( look.Icons )
				&& m.Position.Distance( position ) < 5 * FrostbiteModelLoader.Scale ) ) continue;
			markers.Add( new FrostbiteMinimapMarker { Position = position, Label = marker.Label, Team = look.Team, Stage = marker.Stage, Icons = look.Icons.ToList() } );
		}
		return markers;
	}

	sealed class Timings
	{
		readonly System.Diagnostics.Stopwatch _watch = System.Diagnostics.Stopwatch.StartNew();
		readonly List<string> _steps = new();
		public void Mark( string step ) { _steps.Add( $"{step} {_watch.Elapsed.TotalSeconds:0.0}s" ); _watch.Restart(); }
		public override string ToString() => string.Join( ", ", _steps );
	}

	static string FileName( string path ) => path[(path.LastIndexOf( '/' ) + 1)..];
}
