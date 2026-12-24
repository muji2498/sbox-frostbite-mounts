using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Levels;

/// <summary>
/// How much of a hit's damage one material takes from another, for an attacker's material (a bullet's, say) and a target's.
/// </summary>
public readonly record struct MaterialDamage( float Multiplier, float Threshold )
{
	public static readonly MaterialDamage None = new( 1, 0 );

	/// <summary>
	/// The damage a hit of <paramref name="damage"/> deals: none under the threshold.
	/// </summary>
	public float Apply( float damage ) => damage < Threshold ? 0 : damage * Multiplier;
}

/// <summary>
/// A level's material grid (LevelData.RuntimeMaterialGrid): for each pair of materials, how they interact.
/// Only the damage relations are read.
/// </summary>
public sealed class MaterialGrid
{
	readonly int[] _indexMap;
	readonly MaterialDamage?[,] _damage;

	MaterialGrid( int[] indexMap, MaterialDamage?[,] damage )
	{
		_indexMap = indexMap;
		_damage = damage;
	}

	/// <summary>
	/// How a thing takes hits, from its packed MaterialDecl: the index of its physics property, its top byte, which the damage relations go by.
	/// </summary>
	public static int IndexOf( uint packed ) => (int)(packed >> 24);

	/// <summary>
	/// What a thing is made of, from its packed MaterialDecl: the index of its physics material, the byte below the top one, which the
	/// sounds, effects and decals go by. The low bits are flags.
	/// </summary>
	public static int MaterialOf( uint packed ) => (int)(packed >> 16) & 0xFF;

	/// <summary>
	/// What a hit by <paramref name="attacker"/> does to <paramref name="target"/> (material indices).
	/// </summary>
	public MaterialDamage Damage( int attacker, int target )
	{
		int row = Row( attacker ), column = Row( target );
		if ( row < 0 || column < 0 || row >= _damage.GetLength( 0 ) || column >= _damage.GetLength( 1 ) ) return MaterialDamage.None;
		return _damage[row, column] ?? MaterialDamage.None;
	}

	/// <summary>
	/// What a hit by <paramref name="attacker"/> does to a thing made of <paramref name="targets"/>: its most damaging
	/// material, as a hit's shape isn't known.
	/// </summary>
	public MaterialDamage Damage( int attacker, IReadOnlyList<int> targets )
	{
		if ( targets is not { Count: > 0 } ) return MaterialDamage.None;
		return targets.Select( t => Damage( attacker, t ) ).MaxBy( d => d.Multiplier );
	}

	int Row( int material ) => material >= 0 && material < _indexMap.Length ? _indexMap[material] : -1;

	sealed class Known : ConcurrentDictionary<string, MaterialGrid>;

	/// <summary>
	/// The grid a level names, or null if it names none or it can't be read; only a grid read is kept.
	/// </summary>
	public static MaterialGrid Of( AssetDatabase db, string levelName )
	{
		var grids = db.Extension( _ => new Known() );
		if ( grids.TryGetValue( levelName, out var known ) ) return known;
		try
		{
			var grid = Resolve( db, db.GetPartition( levelName )?.Root?["RuntimeMaterialGrid"] );
			return grid is null ? null : grids[levelName] = Read( grid );
		}
		catch ( Exception e )
		{
			db.Log?.Invoke( $"couldn't read {levelName}'s material grid: {e.Message}" );
			return null;
		}
	}

	static MaterialGrid Read( EbxObject grid )
	{
		var map = grid.GetArray( "MaterialIndexMap" ).Select( Convert.ToInt32 ).ToArray();
		var rows = grid.GetArray( "InteractionGrid" ).Select( Deref ).ToList();
		int columns = rows.Count == 0 ? 0 : rows.Max( r => r?.GetArray( "Items" ).Count ?? 0 );
		var damage = new MaterialDamage?[rows.Count, columns];
		for ( int r = 0; r < rows.Count; r++ )
		{
			var items = rows[r]?.GetArray( "Items" ).Select( Deref ).ToList() ?? new List<EbxObject>();
			for ( int c = 0; c < items.Count; c++ )
			{
				if ( items[c] is not { } pair ) continue;
				var relation = pair.GetArray( "PhysicsMaterialProperties" ).Concat( pair.GetArray( "PhysicsPropertyProperties" ) )
					.Select( Deref ).FirstOrDefault( o => o?.Type == "MaterialRelationDamageData" );
				if ( relation is not null )
					damage[r, c] = new MaterialDamage( relation.Get( "DamageProtectionMultiplier", 1f ), relation.Get( "DamageProtectionThreshold", 0f ) );
			}
		}
		return new MaterialGrid( map, damage );
	}

	/// <summary>
	/// The materials a physics asset's shapes are made of, from the table its resource keeps after its header
	/// (count and offset at 0x28): each a packed MaterialDecl. The default material (index 0) is left out.
	/// </summary>
	public static int[] PhysicsMaterials( AssetDatabase db, EbxObject physicsEntity )
	{
		if ( Resolve( db, physicsEntity?["Asset"] )?["Name"] is not string name || !db.Res.TryGetValue( name, out var res ) ) return Array.Empty<int>();
		var data = db.GetResData( res );
		if ( data is null || data.Length < 0x30 ) return Array.Empty<int>();
		uint count = BitConverter.ToUInt32( data, 0x28 ), at = BitConverter.ToUInt32( data, 0x2C );
		if ( count > 256 || at + count * 4 > data.Length ) return Array.Empty<int>();
		return Enumerable.Range( 0, (int)count ).Select( i => IndexOf( BitConverter.ToUInt32( data, (int)at + i * 4 ) ) )
			.Where( m => m > 0 ).Distinct().ToArray();
	}

	// An object a pointer names, in its own partition or another.
	static EbxObject Resolve( AssetDatabase db, object value )
	{
		if ( Deref( value ) is { } local ) return local;
		if ( value is not EbxPointer { External: { } external } || db.ResolveFileGuid( external.FileGuid, "" ) is not { } name ) return null;
		var partition = db.GetPartition( name );
		return partition?.Objects.FirstOrDefault( o => o.InstanceGuid == external.ClassGuid ) ?? partition?.Root;
	}

	static EbxObject Deref( object value ) => value switch
	{
		EbxObject o => o,
		EbxPointer { Internal: { } i } => i,
		_ => null,
	};
}
