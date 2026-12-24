using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Levels;

/// <summary>
/// Light Enlighten baked for a level: Light is the asset that holds it, Scene the one that says where in the level it goes.
/// </summary>
public readonly record struct LevelBakedLight( string Light, string Scene, int Priority );

/// <summary>
/// The light baked for the level.
/// </summary>
public sealed partial class LevelReader
{
	readonly List<LevelBakedLight> _bakedLights = new();
	readonly HashSet<string> _lightScenes = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// The light baked for what loads with the level, the highest priority first. A level can name another platform's too,
	/// whose scene isn't among those it loads.
	/// </summary>
	public IReadOnlyList<LevelBakedLight> BakedLights
	{
		get
		{
			var loaded = _bakedLights.Where( b => _lightScenes.Contains( b.Scene ) ).ToList();
			return (loaded.Count > 0 ? loaded : _bakedLights).OrderByDescending( b => b.Priority ).ToList();
		}
	}

	void ReadBakedLight( EbxObject o )
	{
		if ( o.Get( "Enable", true ) && NameOf( o["EnlightenData"] ) is { } light && NameOf( o["DynamicEnlightenData"] ) is { } scene )
			_bakedLights.Add( new LevelBakedLight( light, scene, ToInt( o["Priority"] ) ) );
	}

	string NameOf( object reference ) => reference is EbxPointer { External: { } x } ? _db.ResolveFileGuid( x.FileGuid, "" ) : null;

	/// <summary>
	/// The probes of the light baked for the level, null without any. The parts of a campaign level can each have light of
	/// their own: where two reach, the one with the higher priority counts.
	/// </summary>
	public BakedProbes ReadBakedProbes()
	{
		if ( _db.Formats.BakedLight is not { } reader ) return null;
		var grids = BakedLights.SelectMany( b => reader.ReadProbes( _db, b ) ).ToList();
		return grids.Count > 0 ? new BakedProbes( grids ) : null;
	}
}
