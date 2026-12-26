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
	/// Assets of any of <paramref name="types"/> in any of <paramref name="folders"/>, wherever those lie: an expansion has its own.
	/// </summary>
	public IReadOnlyList<string> FindByRootType( string[] folders, params string[] types ) =>
		folders.Length == 0 ? Array.Empty<string>() : CachedNames( $"frostbite-type-{string.Join( '-', types )}-in-{string.Join( '-', folders ).Replace( '/', '_' )}", $"{string.Join( " and ", types )} in {string.Join( ", ", folders )}",
			() => OfRootType( Ebx.Values.Where( e => GameConventions.Mentions( e.Name, folders ) ), types ) );

	List<string> OfRootType( IEnumerable<EbxAssetInfo> assets, params string[] types )
	{
		var candidates = assets.Where( e => !Res.ContainsKey( e.Name ) ).ToList();
		var rootTypes = ReadEach( candidates, e => new EbxReader( GetEbxData( e ) ).RootType );
		return candidates.Where( e => types.Contains( rootTypes.GetValueOrDefault( e ) ) ).Select( e => e.Name ).ToList();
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
