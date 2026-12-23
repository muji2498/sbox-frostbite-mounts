using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;
using Frostbite.FileSystem;
using Frostbite.IO;

namespace Frostbite;

public sealed partial class AssetDatabase
{
	List<Resources.Skeleton> _skeletons;
	readonly object _skeletonLock = new();

	public List<Resources.Skeleton> Skeletons
	{
		get
		{
			lock ( _skeletonLock )
			{
				if ( _skeletons != null ) return _skeletons;

				var list = new List<Resources.Skeleton>();
				foreach ( var e in Ebx.Values )
				{
					if ( MayBeSkeleton( e.Name ) && ReadSkeleton( e.Name ) is { } s ) list.Add( s );
				}

				Log?.Invoke( $"Found {list.Count} skeletons" );
				return _skeletons = list;
			}
		}
	}

	Resources.Skeleton ReadSkeleton( string name )
	{
		try
		{
			var reader = new EbxReader( GetEbxData( name ) );
			return reader.RootType == "SkeletonAsset" ? Resources.Skeleton.FromEbx( name, reader.ReadPartition().Root ) : null;
		}
		catch { return null; }
	}

	// Only what's named for one is read for its type. What has a resource of its own name (a skeleton's mesh, a basket's
	// texture) belongs to that.
	bool MayBeSkeleton( string name ) =>
		GameConventions.Under( name, Conventions.SkeletonRoots ) || (!Res.ContainsKey( name ) && (name.Contains( "ske", StringComparison.OrdinalIgnoreCase )
			|| name.EndsWith( "_skl", StringComparison.OrdinalIgnoreCase ) || name.EndsWith( "_rig", StringComparison.OrdinalIgnoreCase )));

	// Skeletons that follow a mesh about as closely as each other: within so many meters, or so much of the closest's distance.
	const float SameFit = 0.01f, SameFitShare = 0.1f;

	// A skeleton with nothing else to say it's a mesh's own has to follow it within so many meters.
	const float FollowsWithin = 0.25f;

	/// <summary>
	/// The skeleton a skinned mesh hangs on. Meshes don't reference theirs, so it's the one with the bones the mesh names,
	/// then with as many as it says, then in its own folder, then whose bones follow it most closely; of those that do
	/// equally, the closest in the asset tree. Null where none suits it.
	/// </summary>
	public Resources.Skeleton FindSkeleton( string meshName, Resources.MeshSet mesh, Resources.SkeletonFit fit )
	{
		var folder = FolderOf( meshName );
		var found = Closest( Skeletons, meshName, mesh, fit );
		if ( found is not null && (fit.IsNamed || FolderOf( found.Name ).Equals( folder, StringComparison.OrdinalIgnoreCase ) || fit.Distance( found ) <= FollowsWithin) ) return found;

		// Some skeletons are named like any other asset, beside their mesh.
		var beside = FindByRootType( folder, "SkeletonAsset" ).Where( n => FolderOf( n ).Equals( folder, StringComparison.OrdinalIgnoreCase ) ).Select( ReadSkeleton ).Where( s => s is not null );
		return Closest( beside, meshName, mesh, fit ) ?? (found?.BoneCount == mesh.BoneCount - fit.ProceduralBones ? found : null);
	}

	Resources.Skeleton Closest( IEnumerable<Resources.Skeleton> skeletons, string meshName, Resources.MeshSet mesh, Resources.SkeletonFit fit )
	{
		var found = skeletons.Where( s => s.BoneCount > fit.MaxBone && (!fit.IsNamed || fit.NamesShared( s ) > 0) ).ToList();
		found = Best( found, fit.NamesShared );
		// The count a mesh states takes in its procedural bones.
		found = Best( found, s => s.BoneCount == mesh.BoneCount - fit.ProceduralBones ? 1 : 0 );
		var folder = FolderOf( meshName );
		found = Best( found, s => FolderOf( s.Name ).Equals( folder, StringComparison.OrdinalIgnoreCase ) ? 1 : 0 );
		if ( found.Count > 1 )
		{
			var distances = found.ToDictionary( s => s, fit.Distance );
			float closest = distances.Values.Min();
			found.RemoveAll( s => distances[s] > closest + Math.Max( SameFit, closest * SameFitShare ) );
		}
		return found.MaxBy( s => CommonFolders( meshName, s.Name ) * 10
			+ (GameConventions.Mentions( s.Name, Conventions.PreferredSkeletonPaths ) ? 25 : 0)
			- (GameConventions.Mentions( s.Name, Conventions.AvoidedSkeletonWords ) ? 5 : 0) );
	}

	static string FolderOf( string name ) => name[..(name.LastIndexOf( '/' ) + 1)];

	static List<Resources.Skeleton> Best( List<Resources.Skeleton> skeletons, Func<Resources.Skeleton, int> score )
	{
		if ( skeletons.Count < 2 ) return skeletons;
		var scores = skeletons.Select( score ).ToList();
		int best = scores.Max();
		return skeletons.Where( ( _, i ) => scores[i] == best ).ToList();
	}

	static int CommonFolders( string a, string b )
	{
		var pa = a.Split( '/' );
		var pb = b.Split( '/' );
		int n = 0;
		while ( n < pa.Length - 1 && n < pb.Length - 1 && pa[n] == pb[n] ) n++;
		return n;
	}
}
