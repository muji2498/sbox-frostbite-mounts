using System;
using System.Collections.Generic;
using System.Linq;

namespace Frostbite.Ant;

/// <summary>
/// Animation lookups across ANT asset banks and level animation sets.
/// </summary>
public sealed class AntLibrary
{
	public AntBank Set { get; }

	readonly GameConventions _conventions;
	readonly Dictionary<Guid, AntObject> _clipByAnim = new();
	readonly List<AntBank> _shared = new();
	readonly Dictionary<string, AntObject> _controllerByName = new( StringComparer.OrdinalIgnoreCase );

	static bool IsClipController( AntObject o ) => o.Type is "ClipControllerData" or "ClipControllerAsset";

	public AntLibrary( AntBank animationSet, IEnumerable<AntBank> shared = null, GameConventions conventions = null )
	{
		Set = animationSet;
		_conventions = conventions ?? GameConventions.Default;
		if ( shared is not null ) _shared.AddRange( shared );
		foreach ( var o in Set.Objects )
			if ( IsClipController( o ) && o.Name is { } n ) _controllerByName.TryAdd( n, o );
		foreach ( var o in Set.Objects )
		{
			if ( !IsClipController( o ) ) continue;
			if ( o["Anim"] is Guid anim && anim != Guid.Empty ) _clipByAnim.TryAdd( anim, o );
			if ( o["Anims"] is object[] anims )
				foreach ( var a in anims.OfType<Guid>() )
					if ( a != Guid.Empty ) _clipByAnim.TryAdd( a, o );
		}
	}

	public static AntLibrary Load( AssetDatabase db, Action<string> log = null )
	{
		// Every level's own animation set carries the soldier and weapon controllers; its game modes' banks don't.
		var candidates = db.Res.Values.Where( r => r.ResType == AntBank.ResType && GameConventions.Under( r.Name, db.Conventions.AnimationSetRoots ) && IsLevelSet( r.Name ) )
			.Select( r => r.Name ).Order( StringComparer.OrdinalIgnoreCase );
		foreach ( var name in candidates )
		{
			var res = db.Res[name];
			try
			{
				var bank = new AntBank( db.GetResData( res ) );
				if ( bank.Packaging != 3 || !bank.Objects.Any( IsClipController ) ) continue;
				log?.Invoke( $"Animation set: {name} ({bank.Objects.Count} objects)" );
				return new AntLibrary( bank, SharedBanks( db, name, log ).ToList(), db.Conventions );
			}
			catch ( Exception e )
			{
				log?.Invoke( $"Couldn't read animation set {name}: {e.Message}" );
			}
		}
		return null;
	}

	// A level's animation set is named after its folder, then its platform.
	static bool IsLevelSet( string name )
	{
		var parts = name.Split( '/' );
		return parts.Length >= 2 && parts[^1].StartsWith( parts[^2] + "_", StringComparison.OrdinalIgnoreCase );
	}

	static IEnumerable<AntBank> SharedBanks( AssetDatabase db, string setName, Action<string> log )
	{
		var folder = setName[..(setName.LastIndexOf( '/' ) + 1)];
		foreach ( var (name, res) in db.Res.Where( r => r.Value.ResType == AntBank.ResType && r.Key.StartsWith( folder, StringComparison.OrdinalIgnoreCase )
			&& !r.Key.Equals( setName, StringComparison.OrdinalIgnoreCase ) && r.Key.IndexOf( '/', folder.Length ) < 0 ) )
		{
			AntBank bank = null;
			try { bank = new AntBank( db.GetResData( res ) ); }
			catch ( Exception e ) { log?.Invoke( $"Couldn't read animation bank {name}: {e.Message}" ); }
			if ( bank is not null ) yield return bank;
		}
	}

	public AntObject SharedAnimation( string controllerName )
	{
		if ( !_controllerByName.TryGetValue( controllerName, out var controller ) || controller["Anim"] is not Guid anim || anim == Guid.Empty ) return null;
		foreach ( var bank in _shared )
			if ( bank.ByGuid.GetValueOrDefault( anim ) is { } o && o.Type.EndsWith( "AnimationAsset", StringComparison.Ordinal ) ) return o;
		return null;
	}

	public AntObject WeaponAssetFor( AntBank gunBank )
	{
		var mine = new HashSet<Guid>( gunBank.Objects.Select( o => Short( o.Guid ) ) );
		AntObject best = null;
		int bestCount = 0;
		foreach ( var w in Set.Objects.Where( o => o.Type == "WeaponAsset" ) )
		{
			int n = Refs( w["Weapons"] ).Select( Find ).Count( c => c?["Anim"] is Guid a && mine.Contains( a ) );
			if ( n > bestCount ) { best = w; bestCount = n; }
		}
		return best;
	}

	public Dictionary<Guid, int> WeaponState( AntObject weaponAsset )
	{
		var state = new Dictionary<Guid, int>();
		foreach ( var field in new[] { "WeaponEnum", "WeaponClassEnum" } )
		{
			if ( Find( weaponAsset?[field] is Guid p ? p : Guid.Empty ) is not { } pair ) continue;
			if ( pair["GameStateEnumeration"] is Guid e && Find( pair["Enumerator"] is Guid v ? v : Guid.Empty ) is { } value )
				state[e] = value.Get( "Value", 0 );
		}
		return state;
	}

	public List<AntObject> Reachable( AntObject root, IReadOnlyDictionary<Guid, int> state )
	{
		var found = new List<AntObject>();
		var seen = new HashSet<AntObject>();
		var stack = new Stack<AntObject>();
		stack.Push( root );
		while ( stack.Count > 0 )
		{
			var o = stack.Pop();
			if ( o is null || !seen.Add( o ) || (o != root && NotPlayback.Contains( o.Type )) ) continue;
			if ( o.Type == "ClipControllerData" ) { found.Add( o ); continue; }

			if ( o.Type == "IndexChooserData" && o["IndexAsset"] is Guid index && state.TryGetValue( index, out int choice ) )
			{
				var choices = o["ChoiceSubjects"] as object[] ?? Array.Empty<object>();
				if ( choice >= 0 && choice < choices.Length && choices[choice] is Guid pick ) stack.Push( Find( pick ) );
				continue;
			}

			foreach ( var kv in o.Fields )
			{
				if ( kv.Key.StartsWith( "__", StringComparison.Ordinal ) ) continue;
				if ( kv.Value is long || kv.Value is object[] { Length: > 0 } a && a.All( x => x is long ) )
					foreach ( var e in Set.Embedded( o, kv.Key ) ) stack.Push( e );
				else
					foreach ( var g in Refs( kv.Value ) ) stack.Push( Find( g ) );
			}
		}
		return found;
	}

	static readonly HashSet<string> NotPlayback = new( StringComparer.Ordinal )
	{
		"EnumerationAsset", "EnumerationValueAsset", "EnumerationEnumeratorPair", "GameStateEnumerationAsset", "LayoutHierarchyAsset",
		"ChannelToDofAsset", "BranchTypeAsset", "BoolAsset", "FloatAsset", "IntAsset", "ExpressionBoolAsset", "ExpressionFloatAsset",
		"CurveBlendPolicyData", "BezierBlendPolicyData", "AccelBlendPolicyData", "TimeScaleBlendPolicyData", "WeaponAsset",
		"NullControllerData", "SkeletonAsset", "RigAsset", "FbTagAsset", "BlendMaskAsset", "BlendMaskListData", "Vector3Asset",
		"SpeedCurveAsset", "EnumBoolAsset", "BoolCopyAsset", "StateflowData",
	};

	static IEnumerable<Guid> Refs( object value )
	{
		switch ( value )
		{
			case Guid g when g != Guid.Empty: yield return g; break;
			case object[] list: foreach ( var x in list ) foreach ( var g in Refs( x ) ) yield return g; break;
			case AntObject o: foreach ( var kv in o.Fields ) if ( kv.Key != "__guid" ) foreach ( var g in Refs( kv.Value ) ) yield return g; break;
		}
	}

	public List<AntObject> FireControllers( AntObject weaponAsset )
	{
		var pair = Find( weaponAsset?["WeaponClassEnum"] is Guid c ? c : Guid.Empty );
		if ( pair?.Name is not { } cls || !_conventions.FireChoosers.TryGetValue( cls, out var rootName ) || Named( rootName ) is not { } root )
			return new List<AntObject>();
		return Reachable( root, WeaponState( weaponAsset ) );
	}

	public List<AntObject> SprintControllers( AntObject weaponAsset ) =>
		weaponAsset is not null && !string.IsNullOrEmpty( _conventions.SprintChooser ) && Named( _conventions.SprintChooser ) is { } root ? Reachable( root, WeaponState( weaponAsset ) ) : new List<AntObject>();

	public AntObject AnimationFor( AntObject controller, AntBank gunBank )
	{
		if ( controller?["Anim"] is not Guid anim || anim == Guid.Empty ) return null;
		if ( gunBank is not null )
			foreach ( var o in gunBank.Objects )
				if ( (o.Guid == anim || Short( o.Guid ) == anim) && o.Type.EndsWith( "AnimationAsset", StringComparison.Ordinal ) ) return o;
		foreach ( var bank in _shared )
			if ( bank.ByGuid.GetValueOrDefault( anim ) is { } o && o.Type.EndsWith( "AnimationAsset", StringComparison.Ordinal ) ) return o;
		return null;
	}

	public List<(string Tag, float Time)> SequenceTags( AntObject anim )
	{
		var result = new List<(string, float)>();
		if ( anim is null ) return result;
		if ( _actorsByAnim is null )
		{
			_actorsByAnim = new Dictionary<Guid, List<AntObject>>();
			foreach ( var actor in Set.Objects.Where( o => o.Type == "SequenceActorData" ) )
				foreach ( var track in Set.Embedded( actor, "Tracks" ) )
					foreach ( var a in Set.Embedded( track, "Anims" ) )
						if ( Find( a["Subject"] is Guid pe ? pe : Guid.Empty ) is { } playback &&
							Find( playback["Subject"] is Guid cc ? cc : Guid.Empty ) is { Type: "ClipControllerData" } controller &&
							controller["Anim"] is Guid animGuid && animGuid != Guid.Empty )
						{
							var key = Short( animGuid );
							if ( !_actorsByAnim.TryGetValue( key, out var list ) ) _actorsByAnim[key] = list = new List<AntObject>();
							if ( !list.Contains( actor ) ) list.Add( actor );
						}
		}

		if ( !_actorsByAnim.TryGetValue( Short( anim.Guid ), out var actors ) ) return result;
		foreach ( var actor in actors )
			foreach ( var set in Set.Embedded( actor, "Tags" ) )
				foreach ( var monitored in Set.Embedded( set, "MonitoredTags" ) )
					if ( Find( monitored["Tag"] is Guid t ? t : Guid.Empty ) is { Type: "FbTagAsset", Name: { } name } )
						result.Add( (name, monitored.Get( "Time", 0f )) );
		return result.Distinct().OrderBy( t => t.Item2 ).ToList();
	}

	Dictionary<Guid, List<AntObject>> _actorsByAnim;

	public AntClip Decode( AntObject anim, AntObject controller )
	{
		var channels = Channels( anim, controller );
		if ( channels is null ) return null;
		return AntDecoder.Decode( anim, channels, controller?.Get( "FPS", 30f ) ?? 30f );
	}

	public AntObject Named( string name )
	{
		if ( _byName is null )
		{
			_byName = new Dictionary<string, AntObject>( StringComparer.OrdinalIgnoreCase );
			foreach ( var o in Set.Objects ) if ( o.Name is { } n ) _byName.TryAdd( n, o );
		}
		return _byName.GetValueOrDefault( name );
	}

	Dictionary<string, AntObject> _byName;

	public static AntBank LoadBank( AssetDatabase db, string antStateName )
	{
		var part = db.GetPartition( antStateName );
		var root = part?.Root;
		if ( root is null || root.Type != "AntStateAsset" ) return null;
		byte[] data = root["StreamingGuid"] is Guid g && g != Guid.Empty ? db.GetChunkData( g )
			: db.Res.TryGetValue( antStateName, out var res ) ? db.GetResData( res ) : null;
		return data is null ? null : new AntBank( data );
	}

	Guid Short( Guid full ) => Set.GuidMap.TryGetValue( full, out var s ) ? s : full;

	AntObject Find( Guid id ) => id == Guid.Empty ? null : Set.ByGuid.GetValueOrDefault( id ) ?? Set.ByGuid.GetValueOrDefault( Short( id ) );
	public AntObject ClipFor( AntObject anim ) => _clipByAnim.GetValueOrDefault( Short( anim.Guid ) ) ?? _clipByAnim.GetValueOrDefault( anim.Guid );

	public AntClip Decode( AntObject anim )
	{
		var clip = ClipFor( anim );
		var channels = Channels( anim, clip );
		if ( channels is null ) return null;
		var decoded = AntDecoder.Decode( anim, channels, clip?.Get( "FPS", 30f ) ?? 30f );
		if ( decoded is not null && clip is not null && (Convert.ToInt32( clip["Modes"] ?? 0 ) & 4) != 0 )
			decoded.Additive = true;
		return decoded;
	}

	public List<(string Name, AntChannelKind Kind)> Channels( AntObject anim, AntObject clip = null )
	{
		clip ??= ClipFor( anim );
		var hierarchy = Find( clip?["Target"] is Guid t ? t : Guid.Empty );
		if ( hierarchy is null ) return null;

		var slots = new List<(string Name, AntChannelKind Kind)>();
		foreach ( var layoutId in (hierarchy["LayoutAssets"] as object[] ?? Array.Empty<object>()).OfType<Guid>() )
		{
			var layout = Find( layoutId );
			if ( layout?.Type == "DeltaTrajLayoutAsset" )
			{
				// The root motion delta layout lists no slots but takes 8.
				for ( int i = 0; i < DeltaTrajectorySlots; i++ ) slots.Add( ($"deltaTraj{i}", AntChannelKind.Other) );
				continue;
			}
			if ( layout?.Type != "LayoutAsset" ) continue;
			foreach ( var entry in (layout["Slots"] as object[] ?? Array.Empty<object>()).OfType<AntObject>() )
				slots.Add( (CleanName( entry["Name"] as string ), Kind( entry.Get( "Type", 0u ) )) );
		}

		var dofMap = Find( clip?["ChannelToDofAsset"] is Guid c ? c : Guid.Empty )
			?? Find( anim["ChannelToDofAsset"] is Guid ac ? ac : Guid.Empty );
		if ( dofMap?["DofIds"] is ushort[] shortDofs )
			return MapDofIds( shortDofs.Select( id => (uint)id ) );
		if ( dofMap?["DofIds"] is uint[] intDofs )
			return MapDofIds( intDofs );
		var index = dofMap?["IndexData"] as byte[];
		if ( index is null ) return slots;

		// Slots are stored in as many bytes as the storage type says: one, or two (high byte first) for rigs with more than 256.
		bool wide = dofMap.Get( "StorageType", 1 ) == 2;
		var ids = wide ? Enumerable.Range( 0, index.Length / 2 ).Select( k => (index[2 * k] << 8) | index[2 * k + 1] ) : index.Select( b => (int)b );
		var channels = new List<(string, AntChannelKind)>( index.Length );
		foreach ( var i in ids )
			channels.Add( i < slots.Count ? slots[i] : ($"dof_{i}", AntChannelKind.Other) );
		return channels;
	}

	Dictionary<uint, (string Name, AntChannelKind Kind)> _dofs;

	List<(string Name, AntChannelKind Kind)> MapDofIds( IEnumerable<uint> dofIds )
	{
		if ( _dofs is null )
		{
			_dofs = new Dictionary<uint, (string, AntChannelKind)>();
			foreach ( var rig in Set.Objects.Where( o => o.Type == "RigAsset" ) )
			{
				uint[] ids = rig["DofIds"] switch
				{
					uint[] u => u,
					ushort[] s => s.Select( x => (uint)x ).ToArray(),
					_ => Array.Empty<uint>(),
				};
				uint[] starts = rig["DofSetIdIndices"] switch
				{
					uint[] u => u,
					ushort[] s => s.Select( x => (uint)x ).ToArray(),
					_ => Array.Empty<uint>(),
				};
				var sets = rig["RigDofSets"] as object[] ?? Array.Empty<object>();
				for ( int s = 0; s < sets.Length && s < starts.Length; s++ )
				{
					var setObj = sets[s] is Guid g ? Find( g ) : null;
					var setSlots = (setObj?["Slots"] as object[] ?? Array.Empty<object>()).OfType<AntObject>().ToList();
					for ( int i = 0; i < setSlots.Count; i++ )
					{
						long at = starts[s] + i;
						if ( at < ids.Length )
							_dofs.TryAdd( ids[at], (CleanName( setSlots[i]["Name"] as string ), Kind( setSlots[i].Get( "Type", 0u ) )) );
					}
				}
			}
		}
		return dofIds.Select( id => _dofs.TryGetValue( id, out var c ) ? c : ($"dof_{id}", AntChannelKind.Other) ).ToList();
	}

	const int DeltaTrajectorySlots = 8;

	internal static AntChannelKind Kind( uint type ) => type switch
	{
		14 => AntChannelKind.Rotation,
		2049856663 => AntChannelKind.Position,
		2049856454 => AntChannelKind.Scale,
		_ => AntChannelKind.Other,
	};

	// Slot names carry a channel suffix: ".q", ".t" or ".s".
	internal static string CleanName( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return "";
		foreach ( var suffix in new[] { ".q", ".t", ".s" } )
			if ( name.EndsWith( suffix, StringComparison.Ordinal ) ) return name[..^suffix.Length];
		return name;
	}

	public IEnumerable<AntObject> Skeletons => Set.Objects.Where( o => o.Type == "SkeletonAsset" );
}
