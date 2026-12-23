using System;
using Frostbite;
using Frostbite.Ant;
using Frostbite.Ebx;
using Frostbite.Resources;

namespace FrostbiteMounts.Bf4;

/// <summary>
/// What every Battlefield 4 first person view model shares.
/// </summary>
sealed class FirstPersonRig
{
	public const string SkeletonName = "animations/skeletons/warsaw1pantske01";
	public const string WeaponSkeletonName = "animations/skeletons/weapon/weaponske01";
	public static readonly string[] ArmsMeshes =
	{
		"characters/arms1p/us_1parms01/us_1parms01_mesh",
		"characters/arms1p/ru_1parms01/ru_1parms01_mesh",
		"characters/arms1p/ch_1parms01/ch_1parms01_mesh",
	};

	public AntLibrary Animations { get; private init; }
	public AntRig Rig { get; private init; }
	public Skeleton WeaponSkeleton { get; private init; }
	public string ArmsMesh { get; private init; }

	static readonly object _lock = new();
	static FirstPersonRig _cached;
	static AssetDatabase _cachedFor;

	public static void Release()
	{
		lock ( _lock ) { _cached = null; _cachedFor = null; }
	}

	public static FirstPersonRig Get( AssetDatabase db )
	{
		lock ( _lock )
		{
			if ( _cachedFor == db ) return _cached;
			_cachedFor = db;
			_cached = null;
			try
			{
				var skeleton = LoadSkeleton( db, SkeletonName );
				var weapon = LoadSkeleton( db, WeaponSkeletonName );
				var animations = AntLibrary.Load( db, s => Log.Info( $"BF4: {s}" ) );
				if ( skeleton is null || weapon is null || animations is null )
				{
					Log.Warning( "BF4: first person rig not found - view models fall back to the bare gun" );
					return null;
				}

				string arms = null;
				foreach ( var name in ArmsMeshes )
					if ( db.Res.ContainsKey( name ) ) { arms = name; break; }

				_cached = new FirstPersonRig { Animations = animations, Rig = new AntRig( skeleton ), WeaponSkeleton = weapon, ArmsMesh = arms };
			}
			catch ( Exception e )
			{
				Log.Warning( $"BF4: couldn't load the first person rig: {e.Message}" );
			}
			return _cached;
		}
	}

	static Skeleton LoadSkeleton( AssetDatabase db, string name )
	{
		var root = db.GetPartition( name )?.Root;
		return root is null ? null : Skeleton.FromEbx( name, root );
	}
}
