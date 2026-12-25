using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Frostbite.Levels;

namespace FrostbiteMounts;

/// <summary>
/// Brings in the rest of a level as it's played. Its scene is built with what stands around where players start; the others
/// of its meshes are read here on worker threads, those that stand out most to whoever is in the level first, and placed a
/// few each frame. Then its buildings are readied to come apart. Each player's machine brings in its own.
/// </summary>
public sealed class FrostbiteStreaming : Component, Component.ExecuteInEditor
{
	[Property] public string Mount { get; set; }
	[Property] public string Level { get; set; }

	/// <summary>The game mode the level was asked for in; null for its own.</summary>
	[Property] public string Mode { get; set; }

	/// <summary>What the level's parts are registered under.</summary>
	[Property] public string Key { get; set; }

	/// <summary>Where players start.</summary>
	[Property] public Vector3 Start { get; set; }

	/// <summary>The meshes still to come, by their places in the level's list of them.</summary>
	[Property] public List<int> Later { get; set; } = new();

	/// <summary>The spawn points that open once everything is in.</summary>
	[Property] public List<GameObject> Spawns { get; set; } = new();

	/// <summary>Milliseconds a frame spent bringing the level in.</summary>
	[Property] public float FrameBudget { get; set; } = 8;

	/// <summary>Whether all of the level is in.</summary>
	public bool Done { get; private set; }

	/// <summary>How far through it is, 0 to 1.</summary>
	internal float Progress { get; private set; }

	/// <summary>What it's doing, for whoever waits for it; empty once it's done.</summary>
	internal string Status { get; private set; } = "";

	// Decoded bytes held for the main thread to take.
	internal const long Budget = 384L * 1024 * 1024;

	// Of a frame that's slow anyway, the share that goes to this, so that it's done all the same.
	const float SlowFrameShare = 0.25f;

	// How many meshes are read at a time: those that stand out most are picked again for each lot, as players move.
	const int AtOnce = 24;

	IEnumerator<bool> _steps;
	Frostbite.AssetDatabase.AssetsAhead _ahead;
	IDisposable _kept;
	// Where whoever is in the level is, for the worker threads that pick what's next.
	readonly object _lock = new();
	List<Vector3> _watchers = new();

	// What the host said of parts that have yet to come in here, in the order it did: each gives whether its part is in.
	readonly List<Func<bool>> _told = new();

	/// <summary>Does what the host says has happened to a part of the level. One that's still to come in here has it done as soon as it's in.</summary>
	internal static void Tell<T>( Func<T> find, Action<T> act ) where T : Component
	{
		bool Done()
		{
			if ( find() is not { } part ) return false;
			act( part );
			return true;
		}
		if ( !Done() ) Game.ActiveScene?.GetAllComponents<FrostbiteStreaming>().FirstOrDefault( s => !s.Done )?._told.Add( Done );
	}

	void CatchUp()
	{
		if ( _told.Count == 0 ) return;
		var told = _told.ToList();
		_told.Clear();
		foreach ( var done in told ) if ( !done() ) _told.Add( done );
	}

	/// <summary>Brings in all that's to come of a scene's levels, for a scene that isn't played.</summary>
	public static async Task Finish( Scene scene )
	{
		foreach ( var level in scene.GetAllComponents<FrostbiteStreaming>().ToList() )
			while ( level.IsValid() && !level.Done )
			{
				using ( scene.Push() ) level.Advance( 100 );
				await GameTask.Delay( 1 );
			}
	}

	protected override void OnUpdate()
	{
		if ( Done ) return;
		// The shaders of what's placed already are asked for first, to be compiled by themselves.
		if ( !Scene.IsEditor && Components.Get<FrostbiteShaderPrograms>() is { HasBegun: false } ) return;
		Advance( Math.Max( FrameBudget, RealTime.Delta * 1000 * SlowFrameShare ) );
	}

	protected override void OnDestroy()
	{
		// Left before it began.
		if ( !Done && _steps is null && Sandbox.Mounting.Directory.Get( Mount ) is FrostbiteGameMount mount )
			_kept = FrostbiteLevelLoader.SourceOf( mount, Key )?.TakeReads();
		Close();
	}

	void Advance( double budget )
	{
		var watchers = new List<Vector3>();
		foreach ( var player in Scene.GetAllComponents<PlayerController>() ) watchers.Add( player.WorldPosition );
		if ( Scene.Camera is { } camera ) watchers.Add( camera.WorldPosition );
		if ( watchers.Count == 0 ) watchers.Add( Start );
		lock ( _lock ) _watchers = watchers;

		_steps ??= Steps().GetEnumerator();
		var clock = Stopwatch.StartNew();
		bool more = false;
		try
		{
			while ( more = _steps.MoveNext() )
				if ( !_steps.Current || clock.Elapsed.TotalMilliseconds >= budget ) break;
		}
		catch ( Exception e )
		{
			more = false;
			Log.Warning( $"Frostbite: the rest of {Level} can't come in: {e.Message}" );
		}
		CatchUp();
		if ( !more ) End();
	}

	// Goes on from what's still to come. Gives true after each bit of work, and false when there's no more to do this frame.
	IEnumerable<bool> Steps()
	{
		if ( Sandbox.Mounting.Directory.Get( Mount ) is not FrostbiteGameMount { IsInstalled: true } mount ) yield break;
		Status = "Loading the rest of the level";
		if ( mount.Database is null ) _ = mount.PrepareAsync();
		while ( mount.Database is null ) yield return false;
		var db = mount.Database;
		var started = Stopwatch.StartNew();

		// What reading it takes from all over the game's files is kept, as it is while the scene is built.
		var source = FrostbiteLevelLoader.SourceOf( mount, Key );
		_kept = source?.TakeReads();
		if ( _kept is null )
		{
			var keeping = GameTask.RunInThreadAsync( () => db.KeepReads( Level ) );
			while ( !keeping.IsCompleted ) yield return false;
			if ( keeping.IsCompletedSuccessfully ) _kept = keeping.Result;
		}
		if ( source is null && mount.GetByPath( FrostbiteLevelLoader.ScenePath( Mount, Level, Mode ) ) is FrostbiteLevelLoader scene )
		{
			var reading = GameTask.RunInThreadAsync( scene.ReadSource );
			while ( !reading.IsCompleted ) yield return false;
			if ( reading.IsCompletedSuccessfully ) source = reading.Result;
		}
		if ( source is null ) yield break;

		var (loader, level, extents) = source;
		var waiting = Later.Where( i => i < level.Meshes.Count ).GroupBy( i => level.Meshes[i].Mesh ).ToDictionary( g => g.Key, g => g.ToList() );
		int meshes = Later.Count, kinds = waiting.Count, placed = 0;
		var placement = loader.Rejoin( GameObject, level );
		var logic = Components.Get<FrostbiteLogic>( true );
		var lods = Components.Get<FrostbiteLods>( true );
		var lightmap = Components.Get<FrostbiteLightmap>( true );

		// Picked on a worker thread.
		var unread = waiting.ToDictionary( w => w.Key, w => w.Value.Select( i => extents[i] ).ToList() );
		IReadOnlyList<string> Next()
		{
			List<Vector3> watchers;
			lock ( _lock ) watchers = _watchers;
			var next = unread.OrderByDescending( u => u.Value.Max( e => watchers.Max( w => FrostbiteLevelLoader.Prominence( e, w ) ) ) ).Take( AtOnce ).Select( u => u.Key ).ToList();
			foreach ( var name in next ) unread.Remove( name );
			return next;
		}

		_ahead = db.ReadAhead( Next, mount.HasLoaded, Budget );
		while ( waiting.Count > 0 )
		{
			if ( !_ahead.TryTake( out var name ) )
			{
				if ( !_ahead.Finished ) { yield return false; continue; }
				name = waiting.Keys.First();
			}
			if ( !waiting.Remove( name, out var indexes ) ) continue;
			var model = loader.LoadMesh( placement, name );
			var folder = model is null ? null : loader.FolderFor( placement, name );
			yield return true;
			foreach ( int index in indexes )
			{
				Later.Remove( index );
				placed++;
				if ( model is null ) continue;
				if ( loader.PlaceMesh( placement, index, model, folder ) is { } go )
				{
					// What's gathered once as the level starts takes it in.
					if ( go.Components.Get<FrostbiteSwitched>( true ) is { } part ) logic?.Join( part );
					if ( go.Components.Get<FrostbiteBaked>( true ) is { } baked ) lightmap?.Light( baked );
					lods?.Add( go );
				}
				Progress = placed / (float)meshes;
				yield return true;
			}
		}
		_ahead.Dispose();
		_ahead = null;
		FrostbiteModelLoader.Keep( Mount, null );
		if ( kinds > 0 )
			Log.Info( $"{mount.Title}: the rest of {Level} in {started.Elapsed.TotalSeconds:0.0}s: {placement.Placed} meshes of {kinds} kinds"
				+ (placement.Missing > 0 ? $", {placement.Missing} models failed to load" : "") + $" ({LoadProfile.Take()})" );

		Status = "Readying the level's buildings";
		started.Restart();
		// What a hit by one material does to another, which the first hit asks for.
		var grid = GameTask.RunInThreadAsync( () => { MaterialGrid.Of( db, Level ); } );
		while ( !grid.IsCompleted ) yield return false;
		foreach ( bool worked in loader.ReadyBuildings( GameObject, level, false ) ) yield return worked;
		if ( level.Structures.Count > 0 ) Log.Info( $"{mount.Title}: readied the buildings of {Level} in {started.Elapsed.TotalSeconds:0.0}s ({LoadProfile.Take()})" );
	}

	void End()
	{
		Done = true;
		Status = "";
		_told.Clear();
		foreach ( var spawn in Spawns ) if ( spawn.IsValid() ) spawn.Enabled = true;
		Spawns.Clear();
		Components.Get<FrostbiteLogic>( true )?.Settle();
		if ( !Scene.IsEditor ) Components.Get<FrostbiteSkyOcclusion>( true )?.Redraw();
		// Kept off the main thread, which has a game to run.
		if ( _kept is { } kept ) _ = GameTask.RunInThreadAsync( kept.Dispose );
		_kept = null;
		Close();
	}

	void Close()
	{
		_steps?.Dispose();
		_steps = null;
		_ahead?.Dispose();
		_ahead = null;
		FrostbiteModelLoader.Keep( Mount, null );
		_kept?.Dispose();
		_kept = null;
	}
}
