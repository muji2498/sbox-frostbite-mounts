using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Levels;

public sealed record LevelDestructible( LevelPiece[] Pieces )
{
	public IEnumerable<int> Parts => Pieces.SelectMany( p => p.States ).Where( s => s.Part >= 0 ).Select( s => s.Part ).Distinct();
}

public sealed record LevelPiece( LevelPieceState[] States, bool Fragile, bool Supported );

public sealed record LevelPieceState( float Health, int Part, LevelPieceEffect[] Effects );

public readonly record struct LevelPieceEffect( string Effect, Matrix Transform );

public sealed record LevelExplosive( float Health, float BlastDamage, float BlastRadius, float InnerBlastRadius, float BlastImpulse,
	string Effect, string Sound, float RespawnMin, float RespawnMax, int[] Materials )
{
	/// <summary>
	/// The health at which it starts to burn, going off by itself after FuseMin to FuseMax seconds (FuseMax 0: it doesn't).
	/// </summary>
	public float FuseHealth { get; init; }
	public float FuseMin { get; init; }
	public float FuseMax { get; init; }
	/// <summary>
	/// The effect it burns with while its fuse runs.
	/// </summary>
	public string FuseEffect { get; init; }
	/// <summary>
	/// What the blast hits with, by its place in a level's material grid; -1 where it isn't known.
	/// </summary>
	public int BlastMaterial { get; init; } = -1;
}

/// <summary>
/// Props that explode or change as they're damaged.
/// </summary>
public sealed partial class LevelReader
{
	public List<LevelExplosive> Explosives { get; } = new();

	readonly Dictionary<EbxObject, int> _explosiveOf = new( ReferenceEqualityComparer.Instance );

	// A blueprint's part sends OnHealthState{n} on reaching its state n: a random delay it starts and that calls back into
	// the part is a fuse when n comes before the explosion's state, and the wait before it's back when n is that state.
	int ExplosiveOf( EbxObject blueprint, EbxObject entity )
	{
		if ( _explosiveOf.TryGetValue( entity, out var known ) ) return known;
		int index = -1;
		var components = entity.GetArray( "Components" ).Select( Deref ).Where( c => c is not null ).ToList();
		foreach ( var part in components.Where( c => c.Type == "PartComponentData" ) )
		{
			var states = part.GetArray( "HealthStates" ).Select( Deref ).Where( s => s is not null ).ToList();
			var state = states.FirstOrDefault( s => s.GetArray( "Objects" ).Select( Deref ).Any( o => o?.Type == "ExplosionEntityData" ) );
			if ( state is null ) continue;
			var objects = state.GetArray( "Objects" ).Select( Deref ).Where( o => o is not null ).ToList();
			var explosion = objects.First( o => o.Type == "ExplosionEntityData" );

			float F( EbxObject o, string field ) => Convert.ToSingle( o?[field] ?? 0f );
			string effect = explosion["DetonationEffect"] is EbxPointer { External: { } e } ? _db.ResolveFileGuid( e.FileGuid, "" ) : null;
			effect ??= EffectsIn( state ).FirstOrDefault();
			var delay = components.FirstOrDefault( c => c.Type == "RandomDelayEntityData" );
			int explodes = states.IndexOf( state );
			int delayed = delay is null ? -1 : DelayedState( blueprint, part, delay, states.Count );
			bool respawns = delay is not null && (delayed < 0 || delayed == explodes);
			bool fuse = delayed >= 0 && delayed < explodes;
			Explosives.Add( new LevelExplosive( F( states[0], "Health" ), F( explosion, "BlastDamage" ), F( explosion, "BlastRadius" ),
				F( explosion, "InnerBlastRadius" ), F( explosion, "BlastImpulse" ), effect, effect is null ? null : SoundOfEffect( effect ),
				respawns ? F( delay, "MinDelay" ) : 0, respawns ? F( delay, "MaxDelay" ) : 0, MaterialGrid.PhysicsMaterials( _db, Deref( entity["PhysicsData"] ) ) )
			{
				FuseHealth = fuse ? F( states[delayed], "Health" ) : 0,
				FuseMin = fuse ? F( delay, "MinDelay" ) : 0,
				FuseMax = fuse ? F( delay, "MaxDelay" ) : 0,
				FuseEffect = fuse ? EffectsIn( states[delayed] ).FirstOrDefault() : null,
				BlastMaterial = Deref( explosion["MaterialPair"] )?["Packed"] is IConvertible packed ? MaterialGrid.IndexOf( Convert.ToUInt32( packed ) ) : -1,
			} );
			index = Explosives.Count - 1;
			break;
		}
		_explosiveOf[entity] = index;
		return index;
	}

	// The health state whose OnHealthState{n} starts the delay; -1 if the blueprint doesn't wire it so.
	static int DelayedState( EbxObject blueprint, EbxObject part, EbxObject delay, int count )
	{
		foreach ( var c in blueprint?.GetArray( "EventConnections" ).Select( Deref ).Where( c => c is not null ) ?? Enumerable.Empty<EbxObject>() )
		{
			if ( !ReferenceEquals( Deref( c["Source"] ), part ) || !ReferenceEquals( Deref( c["Target"] ), delay ) ) continue;
			int id = EventId( c, "SourceEvent" );
			for ( int n = 0; n < count; n++ )
				if ( id == unchecked((int)Frostbite.Audio.FrostbiteHash.Of( $"OnHealthState{n}" )) ) return n;
		}
		return -1;
	}

	IEnumerable<string> EffectsIn( EbxObject state ) => state.GetArray( "Objects" ).Select( Deref )
		.Where( o => o?.Type == "ReferenceObjectData" && Resolve( o["Blueprint"] ) is { Root.Type: "EffectBlueprint" } )
		.Select( o => _db.ResolveFileGuid( ((EbxPointer)o["Blueprint"]).External.Value.FileGuid, "" ) )
		.Where( n => n is not null );

	string SoundOfEffect( string effect )
	{
		try
		{
			var partition = _db.GetPartition( effect );
			return partition?.Objects.Select( o => o["Sound"] ).OfType<EbxPointer>()
				.Select( p => p.External is { } x ? _db.ResolveFileGuid( x.FileGuid, "" ) : null ).FirstOrDefault( n => n is not null );
		}
		catch ( Exception e ) { Warnings.Add( $"couldn't read {effect}: {e.Message}" ); return null; }
	}

	public List<LevelDestructible> Destructibles { get; } = new();

	readonly Dictionary<EbxObject, int> _destructibleOf = new( ReferenceEqualityComparer.Instance );

	int DestructibleOf( EbxObject entity )
	{
		if ( entity is null ) return -1;
		if ( _destructibleOf.TryGetValue( entity, out var known ) ) return known;
		var pieces = new List<LevelPiece>();
		foreach ( var part in entity.GetArray( "Components" ).Select( Deref ).Where( c => c?.Type == "PartComponentData" ) )
		{
			var states = part.GetArray( "HealthStates" ).Select( Deref ).Where( s => s is not null )
				.Select( s => new LevelPieceState( Convert.ToSingle( s["Health"] ?? 0f ), Math.Max( ToInt( s["PartIndex"] ), -1 ), EffectsOf( s ) ) ).ToArray();
			if ( states.Length > 0 ) pieces.Add( new LevelPiece( states, part.Get( "IsFragile", false ), part.Get( "IsSupported", false ) ) );
		}
		int index = -1;
		// Only those with a part no piece starts as: drawn whole they'd show it over the rest.
		var first = pieces.Select( p => p.States[0].Part ).ToHashSet();
		if ( pieces.SelectMany( p => p.States.Skip( 1 ) ).Any( s => s.Part >= 0 && !first.Contains( s.Part ) ) )
		{
			Destructibles.Add( new LevelDestructible( pieces.ToArray() ) );
			index = Destructibles.Count - 1;
		}
		_destructibleOf[entity] = index;
		return index;
	}

	LevelPieceEffect[] EffectsOf( EbxObject state ) => state.GetArray( "Objects" ).Select( Deref )
		.Where( o => o?.Type == "ReferenceObjectData" && Resolve( o["Blueprint"] ) is { Root.Type: "EffectBlueprint" } )
		.Select( o => new LevelPieceEffect( _db.ResolveFileGuid( ((EbxPointer)o["Blueprint"]).External.Value.FileGuid, "" ), Transform( o ) ) )
		.Where( e => e.Effect is not null ).ToArray();

	string EngineSoundOf( EbxPartition vehicle ) =>
		vehicle?.Objects.Where( o => o.Type == "EngineComponentData" ).Select( o => o["SoundEffect"] ).OfType<EbxPointer>()
			.Select( p => p.External is { } x ? _db.ResolveFileGuid( x.FileGuid, "" ) : null ).FirstOrDefault( n => n is not null );
}
