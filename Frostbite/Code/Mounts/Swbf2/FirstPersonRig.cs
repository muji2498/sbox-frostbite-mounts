using System;
using Frostbite;
using Frostbite.Ant;
using Frostbite.Resources;

namespace FrostbiteMounts.Swbf2;

/// <summary>
/// What every STAR WARS Battlefront II first person view model shares: the 1p soldier and weapon skeletons, the hands,
/// and the animation banks, the shared one with every soldier clip and a level's, which holds the weapon assets.
/// </summary>
sealed class FirstPersonRig
{
	const string SkeletonName = "characters/rigs/humanoids/walrus_humanmale_1p";
	const string WeaponSkeletonName = "characters/rigs/weapon/weaponske01";
	const string HandsMesh = "characters/bodyparts/hands_01/hands_01_1p_mesh";
	const string SharedBank = "animations/antanimations/gameplay/bundles/sharedbundles/common/animation/sharedbundleanimation_common_win32_antstate";
	const string LevelBanks = "animations/antanimations/levels/";

	public Ant2Library Animations { get; private init; }
	public AntRig Rig { get; private init; }
	public Skeleton WeaponSkeleton { get; private init; }
	public string Hands { get; private init; }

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
				var shared = db.Res.TryGetValue( SharedBank, out var res ) ? new AntBank( db.GetResData( res ) ) : null;
				var level = LevelBank( db );
				if ( skeleton is null || weapon is null || shared is null || level is null )
				{
					Log.Warning( "SWBF2: first person rig not found - view models fall back to the bare gun" );
					return null;
				}

				_cached = new FirstPersonRig
				{
					Animations = new Ant2Library( new[] { shared, level } ),
					Rig = new AntRig( skeleton ),
					WeaponSkeleton = weapon,
					Hands = db.Res.ContainsKey( HandsMesh ) ? HandsMesh : null,
				};
			}
			catch ( Exception e )
			{
				Log.Warning( $"SWBF2: couldn't load the first person rig: {e.Message}" );
			}
			return _cached;
		}
	}

	// Every multiplayer level's bank holds the weapon assets; the first that has any.
	static AntBank LevelBank( AssetDatabase db )
	{
		foreach ( var name in db.Res.Keys.Where( k => k.StartsWith( LevelBanks + "mp/", StringComparison.OrdinalIgnoreCase ) && k.EndsWith( "_win32_antstate", StringComparison.OrdinalIgnoreCase ) )
			.Order( StringComparer.OrdinalIgnoreCase ) )
		{
			try
			{
				var bank = new AntBank( db.GetResData( db.Res[name] ) );
				if ( bank.Objects.Any( o => o.Type == "WeaponAsset" ) ) return bank;
			}
			catch ( Exception e ) { Log.Trace( $"SWBF2: couldn't read animation bank {name}: {e.Message}" ); }
		}
		return null;
	}

	static Skeleton LoadSkeleton( AssetDatabase db, string name )
	{
		var root = db.GetPartition( name )?.Root;
		return root is null ? null : Skeleton.FromEbx( name, root );
	}
}
