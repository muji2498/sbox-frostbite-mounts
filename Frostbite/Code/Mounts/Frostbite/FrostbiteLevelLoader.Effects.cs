using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Levels;
using Frostbite.Resources;

namespace FrostbiteMounts;

sealed partial class FrostbiteLevelLoader
{
	// The level's effects: every one it places that starts by itself, but not those of breakable props.
	void AddEffects( GameObject root, LevelReader level )
	{
		if ( level.Effects.Count == 0 ) return;
		var group = new GameObject( root, true, "Effects" );
		float windDirection = level.Environment?.WindDirection ?? 0, windStrength = level.Environment?.WindStrength ?? 0;
		FrostbiteEffect Add( string effect, Matrix transform )
		{
			var go = new GameObject( group, true, FileName( effect ) );
			go.WorldTransform = ToTransform( transform ).WithScale( 1 );
			var component = go.AddComponent<FrostbiteEffect>();
			component.Mount = Host.Ident;
			component.Effect = effect;
			component.WindDirection = windDirection;
			component.WindStrength = windStrength;
			return component;
		}

		int placed = 0;
		foreach ( var effect in level.Effects )
		{
			if ( !effect.AutoStart || effect.Effect.Contains( "/destruction/", StringComparison.OrdinalIgnoreCase ) ) continue;
			var emitters = FrostbiteEffect.EmittersOf( Host, effect.Effect );
			bool followsCamera = FrostbiteEffect.FollowsCamera( emitters );
			if ( !emitters.Any( e => FrostbiteEffect.Plays( e ) && (followsCamera || e.Shape != Frostbite.Effects.EmitterShape.Camera) ) ) continue;
			Add( effect.Effect, effect.Transform );
			placed++;
		}

		// None if the level already places its own.
		bool hasAmbience = level.Effects.Any( e => e.AutoStart && FrostbiteEffect.FollowsCamera( FrostbiteEffect.EmittersOf( Host, e.Effect ) ) );
		// Not what the level's weather plays.
		var played = WeatherEffects( level );
		var weather = hasAmbience ? default : level.Effects.Where( e => !e.AutoStart && !played.Contains( e.Effect ) && !e.Effect.Contains( "inside", StringComparison.OrdinalIgnoreCase ) )
			.Select( e => e.Effect ).Distinct( StringComparer.OrdinalIgnoreCase )
			.Select( e => (Effect: e, Emitters: FrostbiteEffect.EmittersOf( Host, e )) )
			.Where( e => FrostbiteEffect.FollowsCamera( e.Emitters ) && e.Emitters.Any( x => FrostbiteEffect.Plays( x ) ) )
			.OrderBy( e => e.Emitters.Where( x => FrostbiteEffect.Plays( x ) ).Sum( x => x.SpawnRate ) )
			.FirstOrDefault();
		if ( weather.Effect is not null ) Add( weather.Effect, Matrix.Identity );
		Log.Info( $"{Host.Title} {levelName}: {placed} effects" + (weather.Effect is null ? "" : $", weather {weather.Effect}") );
	}

	static HashSet<string> WeatherEffects( LevelReader level )
	{
		var effects = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var timelines = level.Fades.SelectMany( f => f.Sources ).Select( s => s.Timeline ).ToHashSet();
		if ( timelines.Count == 0 ) return effects;
		var edges = level.LogicEdges.ToLookup( e => e.From );
		var queue = new Queue<(int Node, int Depth)>();
		var seen = new HashSet<int>();
		for ( int i = 0; i < level.Logic.Count; i++ )
			if ( level.Logic[i] is { Kind: Frostbite.Levels.LevelLogicKind.Timeline } n && timelines.Contains( n.Index ) && seen.Add( i ) ) queue.Enqueue( (i, 0) );
		while ( queue.Count > 0 )
		{
			var (node, depth) = queue.Dequeue();
			if ( level.Logic[node] is { Kind: Frostbite.Levels.LevelLogicKind.Effect, Asset: { } effect } ) effects.Add( effect );
			if ( depth < 6 )
				foreach ( var e in edges[node] ) if ( seen.Add( e.To ) ) queue.Enqueue( (e.To, depth + 1) );
		}
		return effects;
	}

	void AddAmbience( GameObject root, LevelReader level )
	{
		if ( level.SoundAreas.Count == 0 && level.SpotSounds.Count == 0 ) return;
		var db = Host.Database;
		var gains = new Dictionary<string, float>( StringComparer.OrdinalIgnoreCase );
		// The game mixes ambience against a louder bed than an empty level has.
		const float Boost = 1.8f;
		float Gain( string sound ) => gains.TryGetValue( sound, out var g ) ? g : gains[sound] = Boost * FrostbiteAmbienceLoader.GainOf( db, sound );
		string PathOf( string sound, bool mono ) => $"mount://{Host.Ident}/{FrostbiteAmbienceLoader.PathOf( sound, mono )}";

		var ambience = new GameObject( root, true, "Ambience" );
		ambience.AddComponent<FrostbiteAmbience>();
		foreach ( var area in level.SoundAreas )
		{
			var go = new GameObject( ambience, true, FileName( area.Sound ) );
			var component = go.AddComponent<FrostbiteSoundArea>();
			component.Sound = PathOf( area.Sound, false );
			component.Volume = Gain( area.Sound );
			foreach ( var (outline, height) in area.Shapes )
			{
				component.Starts.Add( component.Points.Count );
				component.Points.AddRange( outline.Select( FrostbiteModelLoader.ConvertPosition ) );
				component.Heights.Add( height * FrostbiteModelLoader.Scale );
			}
		}

		var spots = new GameObject( ambience, true, "Spot Sounds" );
		foreach ( var spot in level.SpotSounds )
		{
			var go = new GameObject( spots, true, FileName( spot.Sound ) );
			go.WorldPosition = FrostbiteModelLoader.ConvertPosition( spot.Position );
			var component = go.AddComponent<FrostbiteSpotSound>();
			component.Sound = PathOf( spot.Sound, true );
			component.Volume = Gain( spot.Sound );
			component.Range = 1800;
		}
	}
}
