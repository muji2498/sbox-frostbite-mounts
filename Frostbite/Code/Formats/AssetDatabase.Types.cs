using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite;

public sealed partial class AssetDatabase
{
	// An asset with a resource of its own name belongs to that resource, so isn't read.
	public IReadOnlyList<string> FindByRootType( string prefix, string type ) =>
		CachedNames( $"frostbite-type-{type}-{prefix.Replace( '/', '_' )}", $"{type} under '{prefix}'",
			() => OfRootType( Ebx.Values.Where( e => e.Name.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) ), type ) );

	/// <summary>
	/// Assets of a type in any of <paramref name="folders"/>, wherever those lie: an expansion has its own.
	/// </summary>
	public IReadOnlyList<string> FindByRootType( string[] folders, string type ) =>
		folders.Length == 0 ? Array.Empty<string>() : CachedNames( $"frostbite-type-{type}-in-{string.Join( '-', folders ).Replace( '/', '_' )}", $"{type} in {string.Join( ", ", folders )}", () =>
		{
			var inside = Ebx.Values.Where( e => GameConventions.Mentions( e.Name, folders ) ).ToList();
			(FileSystem as FileSystem.CasFileSystemBase)?.Prefetch( inside.Select( e => e.Data ) );
			return OfRootType( inside, type );
		} );

	List<string> OfRootType( IEnumerable<EbxAssetInfo> assets, string type )
	{
		var found = new List<string>();
		foreach ( var e in assets )
		{
			if ( Res.ContainsKey( e.Name ) ) continue;
			try { if ( new EbxReader( GetEbxData( e ) ).RootType == type ) found.Add( e.Name ); }
			catch { }
		}
		return found;
	}

	/// <summary>
	/// Asset names found by <paramref name="find"/>, kept in the cache under <paramref name="name"/> until the game's files change.
	/// </summary>
	public IReadOnlyList<string> CachedNames( string name, string what, Func<IEnumerable<string>> find )
	{
		var key = CacheKey( name );
		try
		{
			if ( LoadCache?.Invoke( key ) is { Length: > 0 } cached )
				return System.Text.Encoding.UTF8.GetString( cached ).Split( '\n', StringSplitOptions.RemoveEmptyEntries );
		}
		catch { }

		var watch = System.Diagnostics.Stopwatch.StartNew();
		var found = find().ToList();
		Log?.Invoke( $"Found {found.Count} {what} in {watch.ElapsedMilliseconds} ms" );
		// Even an empty list is kept: the trailing line break stands for it.
		try { SaveCache?.Invoke( key, System.Text.Encoding.UTF8.GetBytes( string.Join( '\n', found ) + "\n" ) ); }
		catch { }
		return found;
	}
}
