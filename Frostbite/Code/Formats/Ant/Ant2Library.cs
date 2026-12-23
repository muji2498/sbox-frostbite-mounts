using System;
using System.Collections.Generic;
using System.Linq;

namespace Frostbite.Ant;

/// <summary>
/// Animation lookups across second-version (GD.REF2) banks, which refer to each other by 64-bit keys. A clip names its
/// channels by DOF id; the rigs list every id beside the layouts' slots, which name them.
/// </summary>
public sealed class Ant2Library
{
	readonly List<AntBank> _banks;
	readonly Dictionary<Guid, AntObject> _byKey = new();
	readonly Dictionary<Guid, AntBank> _bankOf = new();
	readonly Dictionary<string, List<AntObject>> _byName = new( StringComparer.OrdinalIgnoreCase );
	Dictionary<uint, (string Name, AntChannelKind Kind)> _dofs;

	public Ant2Library( IEnumerable<AntBank> banks )
	{
		_banks = banks.Where( b => b is not null ).ToList();
		foreach ( var bank in _banks )
			foreach ( var o in bank.Objects )
			{
				if ( o.Guid != Guid.Empty && _byKey.TryAdd( o.Guid, o ) ) _bankOf[o.Guid] = bank;
				if ( o.Name is { Length: > 0 } n )
				{
					if ( !_byName.TryGetValue( n, out var list ) ) _byName[n] = list = new List<AntObject>();
					list.Add( o );
				}
			}
	}

	public AntObject Find( object key ) => key is Guid g && g != Guid.Empty ? _byKey.GetValueOrDefault( g ) : null;

	public AntObject Named( string name, string type = null ) =>
		_byName.GetValueOrDefault( name )?.FirstOrDefault( o => type is null || o.Type == type );

	public IEnumerable<AntObject> OfType( string type ) => _banks.SelectMany( b => b.Objects ).Where( o => o.Type == type );

	/// <summary>A clip controller's animation, decoded, its channels named by the rigs.</summary>
	public AntClip Decode( AntObject controller )
	{
		var anim = Find( controller?["Anim"] );
		if ( anim is null ) return null;
		var ids = Find( anim["ChannelToDofAsset"] )?["DofIds"] as uint[];
		if ( ids is null ) return null;
		var dofs = Dofs();
		var channels = ids.Select( id => dofs.TryGetValue( id, out var c ) ? c : ($"dof_{id}", AntChannelKind.Other) ).ToList();

		// A single pose stores no counts: its rotations come first, then its positions.
		if ( anim.Type == "FrameAnimationAsset" && !anim.Fields.ContainsKey( "QuatCount" ) )
		{
			anim.Fields["QuatCount"] = channels.TakeWhile( c => c.Item2 != AntChannelKind.Position ).Count();
			anim.Fields["Vec3Count"] = channels.Count - (int)anim.Fields["QuatCount"];
		}

		var clip = AntDecoder.Decode( anim, channels, controller.Get( "FPS", 30f ) );
		if ( clip is not null ) clip.Name = controller.Name ?? clip.Name;
		return clip;
	}

	/// <summary>Every DOF id the rigs name, with its slot name and kind.</summary>
	public IReadOnlyDictionary<uint, (string Name, AntChannelKind Kind)> DofNames() => Dofs();

	// Every rig's DOF ids beside its layouts' slots; each layout's ids start where the rig says (a delta trajectory
	// takes ids without slots).
	Dictionary<uint, (string, AntChannelKind)> Dofs()
	{
		if ( _dofs is not null ) return _dofs;
		_dofs = new Dictionary<uint, (string, AntChannelKind)>();
		foreach ( var rig in OfType( "RigAsset" ) )
		{
			var ids = rig["DofIds"] as uint[] ?? Array.Empty<uint>();
			var starts = rig["DofSetIdIndices"] as uint[] ?? Array.Empty<uint>();
			var sets = rig["RigDofSets"] as object[] ?? Array.Empty<object>();
			for ( int s = 0; s < sets.Length && s < starts.Length; s++ )
			{
				var slots = (Find( sets[s] )?["Slots"] as object[] ?? Array.Empty<object>()).OfType<AntObject>().ToList();
				for ( int i = 0; i < slots.Count; i++ )
				{
					long at = starts[s] + i;
					if ( at < ids.Length ) _dofs.TryAdd( ids[at], (AntLibrary.CleanName( slots[i]["Name"] as string ), AntLibrary.Kind( slots[i].Get( "Type", 0u ) )) );
				}
			}
		}
		return _dofs;
	}

	/// <summary>
	/// The clip controllers a weapon picks: each index chooser keyed on the weapon's enumeration, by its name, with the
	/// controllers its choice for the weapon reaches.
	/// </summary>
	public Dictionary<string, List<AntObject>> WeaponClips( string weapon ) => WeaponClips( Named( weapon, "WeaponAsset" ) );

	/// <summary>The same for the weapon asset with this key.</summary>
	public Dictionary<string, List<AntObject>> WeaponClips( Guid weapon ) => WeaponClips( Find( weapon ) is { Type: "WeaponAsset" } asset ? asset : null );

	Dictionary<string, List<AntObject>> WeaponClips( AntObject asset )
	{
		var result = new Dictionary<string, List<AntObject>>( StringComparer.OrdinalIgnoreCase );
		// The weapon's own enumerator picks its own clips; its class's (rifle, pistol...) the clips it shares with its kind.
		foreach ( var field in new[] { "WeaponEnum", "WeaponClassEnum" } )
		{
			var pair = Find( asset?[field] );
			var value = Find( pair?["Enumerator"] );
			if ( pair?["GameStateEnumeration"] is not Guid enumeration || value is null ) continue;
			int index = value.Get( "Value", -1 );

			foreach ( var chooser in OfType( "IndexChooserControllerAsset" ) )
			{
				if ( chooser["IndexAsset"] is not Guid by || by != enumeration ) continue;
				var choices = chooser["ChoiceAssetList"] as object[] ?? Array.Empty<object>();
				if ( index < 0 || index >= choices.Length || Find( choices[index] ) is not { } pick ) continue;
				var clips = Reachable( pick );
				if ( clips.Count > 0 ) result.TryAdd( chooser.Name ?? "", clips );
			}
		}
		return result;
	}

	/// <summary>The clip controllers under a controller: through choosers, layers and sequences.</summary>
	public List<AntObject> Reachable( AntObject root )
	{
		var found = new List<AntObject>();
		var seen = new HashSet<AntObject>();
		// Embedded objects have no key of their own: they carry their owner's bank.
		var stack = new Stack<(AntObject Object, AntBank Bank)>();
		stack.Push( (root, null) );
		while ( stack.Count > 0 )
		{
			var (o, owner) = stack.Pop();
			if ( o is null || !seen.Add( o ) || seen.Count > 4000 ) continue;
			if ( o.Type == "ClipControllerAsset" ) { found.Add( o ); continue; }
			if ( Stops.Contains( o.Type ) ) continue;
			var bank = o.Guid != Guid.Empty ? _bankOf.GetValueOrDefault( o.Guid ) ?? owner : owner;
			foreach ( var kv in o.Fields )
			{
				if ( kv.Key.StartsWith( "__", StringComparison.Ordinal ) ) continue;
				bool embedded = kv.Value is long || kv.Value is object[] { Length: > 0 } list && list.All( x => x is long );
				if ( embedded )
				{
					if ( bank is not null ) foreach ( var e in bank.Embedded( o, kv.Key ) ) stack.Push( (e, bank) );
				}
				else
					foreach ( var g in Keys( kv.Value ) ) stack.Push( (Find( g ), null) );
			}
		}
		return found;
	}

	// What a controller refers to that isn't more of what it plays.
	static readonly HashSet<string> Stops = new( StringComparer.Ordinal )
	{
		"StateFlowTransitionAsset", "StateFlowControllerAsset", "EnumerationAsset", "EnumerationValueAsset", "EnumerationEnumeratorPair",
		"GameStateEnumerationAsset", "LayoutHierarchyAsset", "LayoutAsset", "ChannelToDofAsset", "RigAsset", "SkeletonAsset",
		"TagCollectionSetAsset", "FbTagAsset", "BlendMaskAsset", "WeaponAsset",
	};

	static IEnumerable<Guid> Keys( object value )
	{
		switch ( value )
		{
			case Guid g when g != Guid.Empty: yield return g; break;
			case object[] list: foreach ( var x in list ) foreach ( var g in Keys( x ) ) yield return g; break;
			case AntObject o: foreach ( var kv in o.Fields ) if ( kv.Key != "__guid" && kv.Key != "__key" ) foreach ( var g in Keys( kv.Value ) ) yield return g; break;
		}
	}
}
