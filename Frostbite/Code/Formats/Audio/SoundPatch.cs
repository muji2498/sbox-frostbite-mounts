using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Audio;

/// <summary>
/// A sound patch configuration applied to its source patch.
/// </summary>
public sealed class SoundPatch
{
	public sealed class Sampler
	{
		public EbxObject Node;
		public string Wave;              // SoundWaveAsset name
		public int Variation;
		public float Gain = 1, Pitch = 1;
		public int Loop; // loop mode (3: loops while held)
		public uint? WaveParameter; // asset parameter (name hash)
		public uint? WaveIndexParameter; // index parameter (name hash)
		public uint? TriggerParameter; // trigger parameter (name hash)
	}

	public float Distance { get; set; } = 1;

	public string PatchName { get; private set; }
	public List<Sampler> Samplers { get; } = new();

	readonly AssetDatabase _db;
	readonly Dictionary<uint, float> _config = new();
	readonly Dictionary<Guid, string> _wavesByOwner = new();
	readonly Dictionary<Guid, EbxObject> _nodeConfigs = new();
	readonly Dictionary<int, (EbxObject Node, string Port)> _writers = new();
	readonly List<(EbxObject Node, string Port, EbxObject Data)> _ports = new();
	readonly Dictionary<int, float> _values = new();
	readonly HashSet<int> _evaluating = new();
	readonly Dictionary<EbxObject, EbxObject> _previousGroup = new();
	readonly Dictionary<EbxObject, EbxObject> _groupOwner = new();
	readonly Dictionary<EbxObject, EbxObject> _transformOwner = new();

	SoundPatch( AssetDatabase db ) { _db = db; }

	public static SoundPatch Load( AssetDatabase db, string configName )
	{
		var config = db?.GetPartition( configName )?.Root;
		if ( config?.Type == "SoundPatchAsset" )
		{
			var plain = new SoundPatch( db ) { PatchName = configName };
			plain.Read( db.GetPartition( configName ) );
			return plain;
		}
		if ( config?.Type != "SoundPatchConfigurationAsset" ) return null;

		var patch = new SoundPatch( db );
		if ( config["Sound"] is not EbxPointer { External: { } sound } ) return null;
		patch.PatchName = db.ResolveFileGuid( sound.FileGuid, db.Conventions.SoundRoots );
		var graph = patch.PatchName is null ? null : db.GetPartition( patch.PatchName );
		if ( graph is null ) return null;

		foreach ( var p in config.GetArray( "ParameterConfigs" ) )
			if ( (p as EbxObject ?? (p as EbxPointer)?.Internal) is { } pc && pc["NameHash"] is { } h )
				patch._config[Convert.ToUInt32( h )] = Convert.ToSingle( pc["Value"] );

		foreach ( var r in config.GetArray( "ReferencedData" ).OfType<EbxObject>() )
			if ( r["DataOwner"] is EbxPointer { External: { } owner } && r["SoundData"] is EbxPointer { External: { } data } )
				patch._wavesByOwner[owner.ClassGuid] = db.ResolveFileGuid( data.FileGuid, db.Conventions.SoundRoots );

		foreach ( var n in config.GetArray( "NodeConfigs" ) )
			if ( (n as EbxObject ?? (n as EbxPointer)?.Internal) is { } nc && nc["Node"] is EbxPointer { External: { } node } )
				patch._nodeConfigs[node.ClassGuid] = nc;

		patch.Read( graph );
		return patch;
	}

	void Read( EbxPartition graph )
	{
		foreach ( var o in graph.Objects )
			foreach ( var kv in o.Fields )
				if ( kv.Value is EbxObject { Type: "AudioGraphNodePort" } port )
					_ports.Add( (o, kv.Key, port) );

		// Crossfader groups are also nodes: their Amplitude is an output.
		foreach ( var x in graph.Objects.Where( o => o.Type == "MultiCrossfaderNodeData" ) )
		{
			EbxObject previous = null;
			foreach ( var g in x.GetArray( "CrossfaderGroups" ) )
				if ( (g as EbxObject ?? (g as EbxPointer)?.Internal) is { } group )
				{
					if ( previous is not null ) _previousGroup[group] = previous;
					_groupOwner[group] = x;
					previous = group;
					if ( !graph.Objects.Contains( group ) )
						foreach ( var kv in group.Fields )
							if ( kv.Value is EbxObject { Type: "AudioGraphNodePort" } port ) _ports.Add( (group, kv.Key, port) );
				}
		}

		foreach ( var m in graph.Objects.Where( o => o.Type == "MultipleTransformNodeData" ) )
			foreach ( var t in m.GetArray( "Transforms" ) )
				if ( (t as EbxObject ?? (t as EbxPointer)?.Internal) is { } entry )
					_transformOwner[entry] = m;

		foreach ( var o in graph.Objects.Where( o => o.Type is "AudioGraphParameter" or "AudioGraphAssetParameter" or "AudioGraphEvent" ) )
			if ( o["ValueIndex"] is { } vi ) _writers.TryAdd( Convert.ToInt32( vi ), (o, "param") );
		foreach ( var (node, name, port) in _ports )
			if ( Connected( port ) && IsOutput( node.Type, name ) ) _writers.TryAdd( Slot( port ), (node, name) );

		// Divisible loop players loop a wave cut into segments; step logic samplers step variations by fire rate.
		foreach ( var s in graph.Objects.Where( o => o.Type is "SamplerNodeData" or "DivisibleLoopPlayerNodeData" or "StepLogicSamplerNodeData" ) )
		{
			bool stepLogic = s.Type == "StepLogicSamplerNodeData";
			var sampler = new Sampler { Node = s, Loop = s.Type == "DivisibleLoopPlayerNodeData" ? 3 : s["Loop"] is { } loop ? Convert.ToInt32( loop ) : 0 };
			ResolveWave( s, sampler );
			// What a configuration sets of a sampler itself, by its flags.
			var own = _nodeConfigs.GetValueOrDefault( s.InstanceGuid );
			int set = own is null ? 0 : Convert.ToInt32( own["ConfiguredPropertyFlags"] ?? 0 );
			int waveFlag = stepLogic ? StepConfiguredWave : ConfiguredWave;
			int pitchFlag = stepLogic ? StepConfiguredPitch : ConfiguredPitch;
			if ( (set & waveFlag) != 0 ) sampler.Wave = WaveName( own["Wave"] ) ?? sampler.Wave;
			if ( sampler.Wave is null ) continue;
			sampler.Variation = (int)MathF.Round( Port( s, "Variation", 0 ) );
			sampler.Gain = Port( s, "Amplitude", 1 );
			sampler.Pitch = Port( s, "Pitch", 1 );
			if ( (set & ConfiguredAmplitude) != 0 )
				sampler.Gain = Connected( PortData( s, "Amplitude" ) ) ? sampler.Gain * own.Get( "Amplitude", 1f ) : own.Get( "Amplitude", sampler.Gain );
			if ( (set & pitchFlag) != 0 )
				sampler.Pitch = Connected( PortData( s, "Pitch" ) ) ? sampler.Pitch * own.Get( "Pitch", 1f ) : own.Get( "Pitch", sampler.Pitch );
			if ( sampler.Pitch < 0.1f ) sampler.Pitch = 1;
			sampler.TriggerParameter = ParameterBehind( PortData( s, "Trigger" ) );
			Samplers.Add( sampler );
		}
	}

	// ConfiguredPropertyFlags' bits, in the order of each config's properties.
	const int ConfiguredAmplitude = 1, ConfiguredPitch = 8, ConfiguredWave = 16;
	const int StepConfiguredPitch = 2, StepConfiguredWave = 8;
	const int ClampConfiguredInMin = 1, ClampConfiguredInMax = 2, ClampConfiguredOutMin = 4, ClampConfiguredOutMax = 8;

	void ResolveWave( EbxObject sampler, Sampler into )
	{
		var port = PortData( sampler, "ExternalWave" );
		if ( port is null || !Connected( port ) || !_writers.TryGetValue( Slot( port ), out var w ) )
		{
			into.Wave = WaveName( sampler["Wave"] );
			return;
		}

		var param = Unwrap( w.Node );
		if ( param.Type == "AudioGraphAssetParameter" )
		{
			into.WaveParameter = Hash( param );
			into.Wave = _wavesByOwner.GetValueOrDefault( param.InstanceGuid ) ?? WaveName( param["DefaultValue"] );
		}
		else if ( param.Type == "WaveSwitcherNodeData" )
		{
			var cfg = _nodeConfigs.GetValueOrDefault( param.InstanceGuid );
			var waves = cfg?.GetArray( "Waves" ) is { Count: > 0 } configured ? configured : param.GetArray( "Waves" );
			into.WaveIndexParameter = ParameterBehind( PortData( param, "Index" ) );
			float defIdx = Convert.ToSingle( cfg?["DefaultIndex"] ?? param["DefaultIndex"] ?? 0 );
			int index = Math.Clamp( (int)MathF.Round( Port( param, "Index", defIdx ) ), 0, Math.Max( 0, waves.Count - 1 ) );
			into.Wave = waves.Count > 0 ? WaveName( waves[index] ) : null;
		}
	}

	public List<string> SwitcherWaves( Sampler s )
	{
		var port = PortData( s.Node, "ExternalWave" );
		if ( port is null || !_writers.TryGetValue( Slot( port ), out var w ) || w.Node.Type != "WaveSwitcherNodeData" ) return new List<string>();
		var cfg = _nodeConfigs.GetValueOrDefault( w.Node.InstanceGuid );
		var waves = cfg?.GetArray( "Waves" ) is { Count: > 0 } configured ? configured : w.Node.GetArray( "Waves" );
		return waves.Select( WaveName ).ToList();
	}

	public IEnumerable<string> ConfiguredWaves => _wavesByOwner.Values.Where( v => v is not null );
	public float Parameter( uint hash, float fallback = 0 ) => _config.TryGetValue( hash, out var v ) ? v : fallback;

	string WaveName( object pointer ) => pointer is EbxPointer { External: { } e } ? _db.ResolveFileGuid( e.FileGuid, _db.Conventions.SoundRoots ) : null;

	static EbxObject Unwrap( EbxObject node ) => node.Type == "ReceiveEntry" && node["Source"] is EbxPointer { Internal: { } src } ? src : node;

	static uint Hash( EbxObject param ) => Convert.ToUInt32( param["NameHash"] );

	uint? ParameterBehind( EbxObject port )
	{
		if ( port is null || !Connected( port ) || !_writers.TryGetValue( Slot( port ), out var w ) ) return null;
		var p = Unwrap( w.Node );
		return p.Type is "AudioGraphParameter" or "AudioGraphEvent" ? Hash( p ) : null;
	}

	EbxObject PortData( EbxObject node, string name ) => node[name] as EbxObject is { Type: "AudioGraphNodePort" } p ? p : null;

	static bool Connected( EbxObject port ) => port is not null && port["IsConnected"] is bool b && b;
	static int Slot( EbxObject port ) => Convert.ToInt32( port["ValueIndex"] );

	float Port( EbxObject node, string name, float fallback )
	{
		var port = PortData( node, name );
		if ( port is null ) return fallback;
		float unconnected = port["UnconnectedValue"] is { } u ? Convert.ToSingle( u ) : fallback;
		return Connected( port ) ? Value( Slot( port ), unconnected ) : unconnected;
	}

	float Value( int slot, float fallback )
	{
		if ( _values.TryGetValue( slot, out var cached ) ) return cached;
		if ( !_writers.TryGetValue( slot, out var w ) || !_evaluating.Add( slot ) ) return fallback;
		float v;
		try { v = Evaluate( Unwrap( w.Node ), w.Port, fallback ); }
		finally { _evaluating.Remove( slot ); }
		if ( float.IsNaN( v ) || float.IsInfinity( v ) ) v = fallback;
		return _values[slot] = v;
	}

	float Evaluate( EbxObject n, string output, float fallback )
	{
		float F( string field, float d = 0 ) => n[field] is IConvertible x ? Convert.ToSingle( x ) : d;
		switch ( n.Type )
		{
			case "AudioGraphParameter":
			case "AudioGraphEvent":
				return Parameter( Hash( n ), F( "DefaultValue" ) );

			case "SimpleTransformNodeData":
				return TransformOp( F( "Operation" ), Port( n, "X", 1 ), Port( n, "Y", 1 ) );

			case "MultipleTransformNodeData":
				return EvaluateMultipleTransform( n, null );

			case "MultipleTransformEntry":
				return _transformOwner.TryGetValue( n, out var owner ) ? EvaluateMultipleTransform( owner, n ) : fallback;

			case "ScaleClampNodeData":
			{
				var cfg = _nodeConfigs.GetValueOrDefault( n.InstanceGuid );
				int set = cfg is null ? 0 : Convert.ToInt32( cfg["ConfiguredPropertyFlags"] ?? 0 );
				float x = Port( n, "In", 0 );
				float inMin = (set & ClampConfiguredInMin) != 0 ? cfg.Get( "InMin", 0f ) : Port( n, "InMin", 0 );
				float inMax = (set & ClampConfiguredInMax) != 0 ? cfg.Get( "InMax", 1f ) : Port( n, "InMax", 1 );
				float outMin = (set & ClampConfiguredOutMin) != 0 ? cfg.Get( "OutMin", 0f ) : Port( n, "OutMin", 0 );
				float outMax = (set & ClampConfiguredOutMax) != 0 ? cfg.Get( "OutMax", 1f ) : Port( n, "OutMax", 1 );
				float t = inMax != inMin ? Math.Clamp( (x - inMin) / (inMax - inMin), 0, 1 ) : 0;
				return outMin + (outMax - outMin) * t;
			}

			case "MultiCrossfaderGroup":
			{
				// A crossfader's groups are bands along its control value, each fading in over the previous group's range and out over its own.
				float ctrl = _groupOwner.TryGetValue( n, out var xf ) ? Port( xf, "Control", Distance ) : Distance;
				float Ramp( EbxObject g ) => Ramp01( ctrl, Convert.ToSingle( g["FadeBegin"] ?? 0 ), Convert.ToSingle( g["FadeEnd"] ?? 0 ) );
				var previous = _previousGroup.GetValueOrDefault( n );
				float fadeIn = previous is null ? 1 : Ramp( previous );
				return F( "FadeAmplitude", 1 ) * fadeIn * (1 - Ramp( n ));
			}

			case "Crossfader2NodeData":
			{
				float t = Math.Clamp( Port( n, "Ctrl", 0 ), 0, 1 );
				return output == "CtrlOut1" ? 1 - t : t;
			}

			case "SimpleValueSelectorNodeData":
			{
				var cfg = _nodeConfigs.GetValueOrDefault( n.InstanceGuid );
				var values = cfg?.GetArray( "OutValues" ) is { Count: > 0 } configured ? configured : n.GetArray( "OutValues" );
				int i = (int)MathF.Round( Port( n, "Index", 0 ) );
				return values.Count == 0 ? fallback : Convert.ToSingle( values[Math.Clamp( i, 0, values.Count - 1 )] );
			}

			case "ValueSelectorNodeData":
			{
				var inputs = n.GetArray( "Inputs" ).Select( e => e as EbxObject ?? (e as EbxPointer)?.Internal ).Where( e => e is not null ).ToList();
				int i = (int)MathF.Round( Port( n, "Value", 0 ) );
				return inputs.Count == 0 ? fallback : Port( inputs[Math.Clamp( i, 0, inputs.Count - 1 )], "Input", fallback );
			}

			case "MinMaxValueSelectorNodeData":
			{
				var vals = n.GetArray( "Inputs" ).Select( e => e as EbxObject ?? (e as EbxPointer)?.Internal )
					.Where( e => e is not null ).Select( e => Port( e, "Input", 0 ) ).ToList();
				if ( vals.Count == 0 ) return fallback;
				return output switch
				{
					"MaxValue" => vals.Max(),
					"MinValue" => vals.Min(),
					"MaxIndex" => vals.IndexOf( vals.Max() ),
					_ => vals.IndexOf( vals.Min() ),
				};
			}

			case "ConditionValueGroup":
			{
				float x = Port( n, "X", 0 ), y = Port( n, "Y", 0 );
				bool pass = (int)F( "Condition" ) switch
				{
					0 => MathF.Abs( x - y ) < 1e-4f,
					1 => MathF.Abs( x - y ) >= 1e-4f,
					2 => x < y,
					3 => x > y,
					4 => x <= y,
					5 => x >= y,
					_ => false,
				};
				return pass ? F( "ValueIfTrue", 1 ) : F( "ValueIfFalse", 0 );
			}

			case "ValueCacheNodeData":
				return Port( n, "Value", F( "DefaultValue" ) );

			case "NumberGeneratorNodeData":
			{
				var cfg = _nodeConfigs.GetValueOrDefault( n.InstanceGuid );
				float min = Port( n, "Min", F( "Min" ) );
				float max = Port( n, "Max", F( "Max", 1 ) );
				if ( cfg is not null ) { min = cfg.Get( "Min", min ); max = cfg.Get( "Max", max ); }
				return (min + max) * 0.5f;
			}

			case "LfoNodeData" when output == "Out":
				return (F( "Min" ) + F( "Max", 1 )) * 0.5f;

			case "AdsrNodeData":
				return F( "Scale", 1 );

			case "ArOneShotNodeData":
				return 1;

			case "PhysicsNodeData":
				return output == "Distance" ? Distance : 0;

			case "AreaTypeNodeData":
			case "ListenerAreaTypeNodeData":
				return 0;

			case "MixerReceiveEntry":
				return 0;

			case "ParameterFilterLinearNodeData":
				return Port( n, "In", fallback );

			default:
				return fallback;
		}
	}

	static float TransformOp( float op, float x, float y ) => op switch
	{
		0 => x + y,
		1 => x - y,
		3 => y != 0 ? x / y : 0,
		4 => MathF.Min( x, y ),
		5 => MathF.Max( x, y ),
		_ => x * y,
	};

	float EvaluateMultipleTransform( EbxObject node, EbxObject stopAt )
	{
		float acc = Port( node, "X", 1 );
		foreach ( var item in node.GetArray( "Transforms" ) )
		{
			if ( (item as EbxObject ?? (item as EbxPointer)?.Internal) is not { } entry ) continue;
			float op = entry["Operation"] is { } o ? Convert.ToSingle( o ) : 2;
			acc = TransformOp( op, acc, Port( entry, "Y", 1 ) );
			if ( entry == stopAt ) break;
		}
		return acc;
	}

	static float Ramp01( float x, float begin, float end ) =>
		end > begin ? Math.Clamp( (x - begin) / (end - begin), 0, 1 ) : x >= begin ? 1 : 0;

	static bool IsOutput( string type, string port ) => (type, port) switch
	{
		(_, "Out" or "Output" or "Finished" or "Buffered" or "Position") => true,
		("WaveSwitcherNodeData", "Wave" or "IndexChanged") => true,
		("NumberGeneratorNodeData", "Y") => true,
		("SimpleTransformNodeData" or "MultipleTransformEntry", "Z") => true,
		("MultipleTransformNodeData", "Result") => true,
		("MultiCrossfaderGroup", "Amplitude") => true,
		("Crossfader2NodeData", "CtrlOut1" or "CtrlOut2") => true,
		("MinMaxValueSelectorNodeData", "MaxValue" or "MaxIndex" or "MinValue" or "MinIndex") => true,
		("TimerNodeData", "Tick" or "Progress") => true,
		("AdsrNodeData" or "ArOneShotNodeData", "Value" or "Finished") => true,
		("AreaTypeNodeData" or "ListenerAreaTypeNodeData", "AreaType" or "Result") => true,
		("PhysicsNodeData" or "OrientationNodeData", _) => true,
		_ => false,
	};
}
