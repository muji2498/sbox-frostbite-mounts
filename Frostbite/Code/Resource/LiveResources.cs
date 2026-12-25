using System;
using System.Collections.Concurrent;

namespace FrostbiteMounts;

/// <summary>
/// The models and textures something still draws, by path. A loader asked again once it has let go of what it loaded takes
/// what's still in use from here, so it's neither read again nor held twice.
/// </summary>
static class LiveResources
{
	static readonly ConcurrentDictionary<string, WeakReference<Resource>> Known = new();

	/// <summary>The resource at a path if it's still in use, else a new one from <paramref name="load"/>.</summary>
	public static T Get<T>( string path, Func<T> load ) where T : Resource
	{
		if ( Known.TryGetValue( path, out var known ) && known.TryGetTarget( out var live ) && live is T { IsValid: true } used ) return used;
		var loaded = load();
		if ( loaded is { IsValid: true, IsError: false } ) Known[path] = new( loaded );
		return loaded;
	}

	/// <summary>Whether the resource at a path is still in use.</summary>
	public static bool Has( string path ) => Known.TryGetValue( path, out var known ) && known.TryGetTarget( out var live ) && live.IsValid;

	/// <summary>Forgets what a mount loaded, for one that's going away or reading its game afresh.</summary>
	public static void Release( string mount )
	{
		foreach ( var path in Known.Keys ) if ( path.StartsWith( $"mount://{mount}/", StringComparison.OrdinalIgnoreCase ) ) Known.TryRemove( path, out _ );
	}
}
