using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using FrostbiteMounts;
using Sandbox;
using Sandbox.Mounting;

namespace Editor;

/// <summary>
/// Keeps the asset browser's assets on their mount's own loaders. The engine makes a mount's assets when it's switched on, but
/// not when it's reloaded or its code is: they're left with loaders of the mount before, which a hot reload can empty. A scene
/// whose loader doesn't say it's one can't be opened.
/// </summary>
static class FrostbiteMountAssets
{
	const float CheckEvery = 0.5f;
	static RealTimeUntil _check;

	// The reading of each game its assets were last matched to.
	static Dictionary<string, Guid> _matched = new();

	[EditorEvent.Frame]
	static void Frame()
	{
		if ( !_check ) return;
		_check = CheckEvery;
		foreach ( var info in Directory.GetAll() )
		{
			if ( Directory.Get( info.Ident ) is not FrostbiteGameMount mount || mount.Reading == Guid.Empty ) continue;
			if ( _matched.TryGetValue( info.Ident, out var reading ) && reading == mount.Reading ) continue;
			_matched[info.Ident] = mount.Reading;
			Match( mount );
		}
	}

	static void Match( FrostbiteGameMount mount )
	{
		const BindingFlags Own = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
		var type = typeof( Asset ).Assembly.GetType( "Editor.MountAsset" );
		var file = type?.GetField( "file", Own );
		var source = type?.GetField( "source", Own );
		if ( file is null || source is null )
		{
			Log.Warning( $"{mount.Title}: its assets can't be kept on their loaders: the engine's mount assets have changed" );
			return;
		}

		var loaders = new Dictionary<string, ResourceLoader>( StringComparer.OrdinalIgnoreCase );
		foreach ( var loader in mount.Resources ) loaders[loader.Path] = loader;
		foreach ( var asset in AssetSystem.All.Where( type.IsInstanceOfType ) )
		{
			if ( asset.Path is null || !loaders.TryGetValue( asset.Path, out var loader ) || ReferenceEquals( file.GetValue( asset ), loader ) ) continue;
			file.SetValue( asset, loader );
			source.SetValue( asset, mount );
		}
	}
}
