using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using FrostbiteMounts;
using Sandbox;
using Sandbox.Mounting;

namespace Editor;

/// <summary>
/// Frees a level's models and textures once the last tab showing it closes.
/// </summary>
static class FrostbiteClosedLevels
{
	const string Scheme = "mount://";

	// The levels open in tabs, by path.
	static HashSet<string> _open = new();

	// Collections still to come, and when the next one is due: a closed tab's widgets are gone by the first, and what a
	// collection finalizes lets go of more.
	const int Collections = 4;
	const float CollectEvery = 3;
	static int _collections;
	static RealTimeUntil _collect;

	[EditorEvent.Frame]
	static void Frame()
	{
		var open = SceneEditorSession.All.Select( LevelOf ).Where( level => level is not null ).ToHashSet();
		if ( !open.SetEquals( _open ) )
		{
			var closed = _open.Where( level => !open.Contains( level ) ).ToList();
			_open = open;
			if ( closed.Count > 0 ) Release( closed );
		}

		if ( _collections == 0 || !_collect ) return;
		_collections--;
		_collect = CollectEvery;
		DestroyOrphanedOptions();
		ForgetExpanded();
		ReplaceLastView();
		// Waited for: one in the background leaves much of it behind.
		GC.Collect();
	}

	// The level a tab shows, or the one it's playing; null for a scene that isn't a Frostbite game's.
	static string LevelOf( SceneEditorSession session )
	{
		var path = session.Scene?.Source?.ResourcePath;
		return path is not null && MountOf( path ) is not null ? path : null;
	}

	static FrostbiteGameMount MountOf( string path )
	{
		if ( !path.StartsWith( Scheme, StringComparison.OrdinalIgnoreCase ) ) return null;
		var ident = path[Scheme.Length..];
		return ident.IndexOf( '/' ) is > 0 and var end ? Directory.Get( ident[..end] ) as FrostbiteGameMount : null;
	}

	static void Release( List<string> closed )
	{
		foreach ( var levels in closed.GroupBy( MountOf ).Where( g => g.Key is not null ) )
		{
			levels.Key.ReleaseUnused();
			DropLoaded( levels.Key, levels.ToHashSet( StringComparer.OrdinalIgnoreCase ) );
		}
		_collections = Collections;
		_collect = CollectEvery;
	}

	// Each loader holds what it loaded for as long as its mount is up. One asked again takes what's still drawn from
	// where it is, or loads it afresh. A closed level's scene goes too: it names models made as it was built, such as its
	// terrain, so it has to be built again to have them.
	static void DropLoaded( FrostbiteGameMount mount, HashSet<string> closed )
	{
		const BindingFlags Own = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
		var cached = typeof( ResourceLoader ).GetField( "_cachedResult", Own );
		var invalidate = typeof( ResourceLoader ).GetMethod( "InvalidateCachedResult", Own );
		var destroy = typeof( GameResource ).GetMethod( "DestroyInternal", Own );
		if ( cached is null || invalidate is null || destroy is null )
		{
			Log.Warning( $"{mount.Title}: what its closed levels loaded can't be freed: the engine's resource loaders have changed" );
			return;
		}
		foreach ( var loader in mount.Resources )
		{
			var loaded = cached.GetValue( loader );
			if ( loaded is SceneFile scene && closed.Contains( loader.Path ) ) destroy.Invoke( scene, null );
			else if ( loaded is not (Model or Texture or Material) ) continue;
			invalidate.Invoke( loader, [loaded] );
		}
	}

	// The renderer keeps the last view it drew, and with it that scene's world and all it drew, until it draws another
	// outside a window: so it's given an empty one.
	static void ReplaceLastView()
	{
		if ( !_empty.IsValid() )
		{
			_empty = Scene.CreateEditorScene();
			_empty.Name = "frostbite_empty";
			using ( _empty.Push() ) new GameObject( true, "camera" ).AddComponent<CameraComponent>();
		}
		using var bitmap = new Bitmap( 16, 16 );
		using ( _empty.Push() ) _empty.Camera?.RenderToBitmap( bitmap );
	}

	static Scene _empty;

	// The game view's resolution menu makes options that no widget owns, so they outlive the tab they were made for. Each
	// holds the tab's view, and through it the closed scene and all it drew.
	static void DestroyOrphanedOptions()
	{
		if ( typeof( QObject ).GetField( "AllObjects", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public )?.GetValue( null ) is not IDictionary objects ) return;
		foreach ( var option in objects.Values.OfType<Option>().ToList() )
			if ( option.Triggered?.Target is { } closure && Captured( closure ) is { IsValid: false } ) option.Destroy();
	}

	// The hierarchy remembers what's expanded in each scene, and forgets a closed one's only when the active tab changes:
	// not when it's another tab that closes.
	static void ForgetExpanded()
	{
		if ( SceneTreeWidget.Current is { IsValid: true } tree )
			typeof( SceneTreeWidget ).GetMethod( "CloseItemsFromClosedScenes", BindingFlags.Instance | BindingFlags.NonPublic )?.Invoke( tree, null );
	}

	// The scene view a lambda captured, if it did.
	static SceneViewWidget Captured( object closure ) => closure.GetType()
		.GetFields( BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic )
		.Where( field => field.FieldType == typeof( SceneViewWidget ) )
		.Select( field => field.GetValue( closure ) as SceneViewWidget )
		.FirstOrDefault( view => view is not null );
}
