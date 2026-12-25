using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Frostbite.Dxbc;
using Frostbite.Video;
using Sandbox.UI;

namespace FrostbiteMounts;

/// <summary>
/// Runs a level's materials' own pixel shaders. As its meshes load, each material that has one is listed here and
/// drawn as its maps suggest meanwhile; once the level is up, their shaders are translated off the main thread,
/// written out as HLSL, and compiled into copies of the material's shader, many programs each, and every
/// material moves to its copy as that's ready. What's left to do shows on screen.
/// </summary>
public sealed class FrostbiteShaderPrograms : Component
{
	/// <summary>The mount whose materials it runs.</summary>
	[Property] public string Mount { get; set; }

	/// <summary>What the light its materials give off is brought to the scene's scale by.</summary>
	[Property] public float Luminance { get; set; } = 1;

	// Programs a compiled copy holds: most of a compile is the rest of the shader, however many it has, but none is
	// drawn before they're all done.
	const int Bundle = 128;
	// And letters of them.
	const int BundleText = 500_000;

	// Milliseconds a frame spends loading the textures programs read.
	const double LoadBudget = 4;

	internal sealed class Entry
	{
		// Null for one that's compiled ahead of the material that will run it.
		public Material Material;
		public string Shader;
		// Its key (one translation a key) and what translates it, read off the main thread.
		public Func<(object Key, Func<IPixelProgram> Translate)> Prepare;
		// Gives the material what a program that isn't a surface's own shader reads, its textures in the program's order.
		public Action<Material, Texture[]> Bind;
		// Its translation, kept so a run that starts over needn't read the game for it.
		public IPixelProgram Program;
	}

	static readonly ConcurrentDictionary<string, ConcurrentQueue<Entry>> Pending = new();
	static readonly ConcurrentDictionary<object, IPixelProgram> Translated = new();
	static readonly ConcurrentDictionary<object, bool> Failed = new();
	// The copies that hold programs already compiled, and each one's place in its copy, by the source they were copied from.
	static readonly ConcurrentDictionary<(string Source, string Body), (Shader Shader, int Id)> Compiled = new();

	/// <summary>
	/// Lists a material to run its own shader once compiled. <paramref name="prepare"/> gives what its translation is
	/// shared by and what translates it, which runs once a key; one without a key is the material's alone.
	/// <paramref name="bind"/> gives the material what the program reads, its textures in order, for one that isn't a <see cref="GBufferProgram"/>.
	/// </summary>
	internal static void Add( string mount, Material material, string shader, Func<(object Key, Func<IPixelProgram> Translate)> prepare, Action<Material, Texture[]> bind = null ) =>
		Pending.GetOrAdd( mount, _ => new() ).Enqueue( new Entry { Material = material, Shader = shader, Prepare = prepare, Bind = bind } );

	/// <summary>Drops what's listed and translated for a mount that's going away or reading its game afresh.</summary>
	internal static void Release( string mount )
	{
		ReleaseListed( mount );
		Translated.Clear();
		Failed.Clear();
	}

	/// <summary>Drops what's listed for a mount nothing draws from; its translations stay for when its levels open again.</summary>
	internal static void ReleaseListed( string mount ) => Pending.TryRemove( mount, out _ );

	// Seconds a run lasts before it's worth showing.
	const float ShownAfter = 0.5f;
	RealTimeSince _begun;

	// What it's doing and how far through, for the widget; empty when idle.
	string _status = "";
	// What it's on: the mesh whose shader it's translating, or the shader it's compiling.
	string _detail = "";
	// How far through it is, 0 to 1.
	float _progress;
	bool _running;
	// The materials being worked through: kept so a run that stops (a code reload drops its awaits) starts over.
	List<Entry> _batch;
	// Since the run last moved on; one silent for longer than a compile takes has stopped.
	RealTimeSince _heartbeat;
	const float Stalled = 600;
	GameObject _screen;
	Panel _card, _spinner, _bar;
	Label _title, _subtitle;

	// The mount last asked to read its game, once each.
	FrostbiteGameMount _asked;

	// A code reload makes the mount afresh, which reads its game only when asked: what breaks, plays or draws in the level later needs it.
	void KeepRead()
	{
		if ( Sandbox.Mounting.Directory.Get( Mount ) is not FrostbiteGameMount { IsMounted: true, IsIndexed: false } mount || mount == _asked ) return;
		_asked = mount;
		_ = mount.PrepareAsync();
	}

	bool Listed => Pending.TryGetValue( Mount ?? "", out var listed ) && !listed.IsEmpty;

	/// <summary>Whether what the level starts with has been taken from the list: what's listed from then on waits for the rest of the level.</summary>
	internal bool HasBegun { get; private set; }

	protected override void OnUpdate()
	{
		KeepRead();
		if ( !Listed ) HasBegun = true;
		if ( _running && _heartbeat > Stalled ) _running = false;
		// What comes in as the level plays is compiled together, once it's all in: a copy of a shader takes about as long
		// however few it holds, and what each one holds is the same every time, so it's compiled once ever.
		if ( !_running && (_batch is { Count: > 0 } || Listed && (!HasBegun || Components.Get<FrostbiteStreaming>() is not { Done: false }))
			&& Sandbox.Mounting.Directory.Get( Mount ) is FrostbiteGameMount { Database: not null } ) _ = Run( Pending.GetOrAdd( Mount, _ => new() ) );
		ShowStatus();
	}

	protected override void OnDestroy()
	{
		if ( _screen.IsValid() ) _screen.Destroy();
		// The materials outlive the scene: the next one that draws them takes up what's left.
		if ( _batch is not { Count: > 0 } || Mount is null ) return;
		var queue = Pending.GetOrAdd( Mount, _ => new() );
		foreach ( var entry in _batch ) queue.Enqueue( entry );
		_batch = null;
	}

	async Task Run( ConcurrentQueue<Entry> queue )
	{
		_running = true;
		_heartbeat = 0;
		_begun = 0;
		bool finished = false;
		try
		{
			// The level's first frame drawn before anything slows it.
			await Task.Frame();
			var entries = _batch ??= new List<Entry>();
			while ( queue.TryDequeue( out var entry ) ) entries.Add( entry );
			HasBegun = true;

			// Translated off the main thread, once a shader and its parameters.
			int done = 0;
			_status = $"Translating shaders 0/{entries.Count}";
			await GameTask.RunInThreadAsync( () =>
			{
				foreach ( var entry in entries )
				{
					// Its scene closed: what's left is for the next that draws these.
					if ( !IsValid ) return;
					try
					{
						_detail = entry.Material?.Name ?? "";
						if ( entry.Program is null )
						{
							var (key, translate) = entry.Prepare();
							if ( key is not null && !Translated.ContainsKey( key ) && !Failed.ContainsKey( key ) )
							{
								if ( translate() is { } program ) Translated[key] = program;
								else Failed[key] = true;
							}
							entry.Program = key is null ? translate() : Translated.GetValueOrDefault( key );
						}
					}
					catch ( Exception e ) { Log.Trace( $"{Mount}: shader translation threw {e.Message}" ); }
					_heartbeat = 0;
					_status = $"Translating shaders {++done}/{entries.Count}";
					_progress = done / (float)entries.Count;
				}
			} );
			if ( !IsValid ) return;

			// One function a program, shared by every material whose program reads the same; bundled by the shader they copy.
			var functions = new Dictionary<(string Shader, string Body), List<Entry>>();
			var killFunctions = new Dictionary<(string Shader, string Body), string>();
			foreach ( var entry in entries )
			{
				if ( entry.Program is not { } program ) continue;
				var key = (entry.Shader, program.Function( "Program", false ));
				if ( !functions.TryGetValue( key, out var list ) )
				{
					functions[key] = list = new();
					killFunctions[key] = program.Function( "Kill", true );
				}
				list.Add( entry );
			}

			// Programs compiled before, for another material say, only move what's listed to them.
			var sources = functions.Keys.Select( k => k.Shader ).Distinct().ToDictionary( s => s, s => FileSystem.Mounted.FileExists( s ) ? FileSystem.Mounted.ReadAllText( s ) : "" );
			var ready = functions.Where( f => Compiled.TryGetValue( (sources[f.Key.Shader], f.Key.Body), out var at ) && at.Shader is { IsValid: true } ).ToList();
			foreach ( var f in ready ) functions.Remove( f.Key );
			await Move( ready.Select( f => (f.Value, Compiled[(sources[f.Key.Shader], f.Key.Body)]) ).ToList() );
			if ( !IsValid ) return;

			// A program that isn't a surface's own shader has a copy to itself, ahead of the rest: every material of a copy pays for its longest.
			var bundles = functions.GroupBy( f => (f.Key.Shader, Alone: f.Value[0].Bind is null ? null : f.Key.Body) ).OrderBy( g => g.Key.Alone is null )
				.SelectMany( g => Bundles( g.OrderBy( f => Hash( f.Key.Body ) ) ).Select( chunk => (g.Key.Shader, Programs: chunk) ) ).ToList();

			for ( int b = 0; b < bundles.Count; b++ )
			{
				_heartbeat = 0;
				_status = $"Compiling shaders {b + 1}/{bundles.Count}";
				_progress = b / (float)bundles.Count;
				var (shaderPath, programs) = bundles[b];
				var source = Source( shaderPath, programs.Select( p => (p.Key.Body, killFunctions[p.Key]) ).ToList() );
				if ( source is null ) continue;
				var name = $"frostbite_programs_{Hash( source ):x16}";
				_detail = name;
				Shader shader;
				try { shader = await Shader.CompileAsync( name, source, default ); }
				catch ( Exception e )
				{
					Log.Warning( $"{Mount}: level shaders didn't compile: {e.Message}" );
					continue;
				}
				if ( !IsValid ) return;
				if ( shader is not { IsValid: true } ) continue;
				for ( int id = 0; id < programs.Length; id++ ) Compiled[(sources[shaderPath], programs[id].Key.Body)] = (shader, id);
				await Move( programs.Select( ( p, id ) => (p.Value, (shader, id)) ).ToList() );
				if ( !IsValid ) return;
			}
			finished = true;
		}
		finally
		{
			if ( finished ) _batch = null;
			_status = "";
			_detail = "";
			_running = false;
		}
	}

	static IEnumerable<KeyValuePair<(string Shader, string Body), List<Entry>>[]> Bundles( IEnumerable<KeyValuePair<(string Shader, string Body), List<Entry>>> functions )
	{
		var bundle = new List<KeyValuePair<(string Shader, string Body), List<Entry>>>();
		int text = 0;
		foreach ( var function in functions )
		{
			if ( bundle.Count == Bundle || bundle.Count > 0 && text + function.Key.Body.Length > BundleText )
			{
				yield return bundle.ToArray();
				bundle.Clear();
				text = 0;
			}
			bundle.Add( function );
			text += function.Key.Body.Length;
		}
		if ( bundle.Count > 0 ) yield return bundle.ToArray();
	}

	// Moves materials to the copies that hold their programs.
	async Task Move( List<(List<Entry> Entries, (Shader Shader, int Id) To)> programs )
	{
		var drawn = programs.SelectMany( p => p.Entries.Where( e => e.Material is not null ).Select( e => (Entry: e, p.To) ) ).ToList();
		if ( drawn.Count == 0 || await LoadTextures( drawn.SelectMany( d => d.Entry.Program.Textures ) ) is not { } textures ) return;
		var moved = new HashSet<Material>();
		foreach ( var (entry, to) in drawn )
			if ( Apply( entry, textures, to.Shader, to.Id ) ) moved.Add( entry.Material );
		Redraw( moved );
	}

	// Textures by name, decoded on worker threads and made a few a frame. Null once there's nothing to load them for.
	async Task<Dictionary<string, Texture>> LoadTextures( IEnumerable<string> names )
	{
		if ( Sandbox.Mounting.Directory.Get( Mount ) is not FrostbiteGameMount { Database: { } db } mount ) return null;
		var wanted = names.Distinct().ToList();
		var loaded = new Dictionary<string, Texture>();
		if ( wanted.RemoveAll( MoviePlanes.Has ) > 0 )
		{
			var planes = await FrostbiteMovie.PlanesIn( Scene, Mount );
			if ( !IsValid || mount.Database != db ) return null;
			for ( int i = 0; i < planes.Length; i++ ) loaded[MoviePlanes.All[i]] = planes[i];
		}
		using var ahead = db.ReadTexturesAhead( wanted.Where( name => !mount.HasLoaded( name ) ).ToList(), FrostbiteStreaming.Budget );
		var spent = System.Diagnostics.Stopwatch.StartNew();
		while ( !ahead.Finished )
		{
			bool ready = ahead.TryTake( out var name );
			if ( ready ) loaded[name] = mount.LoadTexture( name, true );
			if ( ready && spent.Elapsed.TotalMilliseconds < LoadBudget ) continue;
			_heartbeat = 0;
			await Task.Frame();
			if ( !IsValid || mount.Database != db ) return null;
			spent.Restart();
		}
		foreach ( var name in wanted ) if ( !loaded.ContainsKey( name ) ) loaded[name] = mount.LoadTexture( name, true );
		return loaded;
	}

	bool Apply( Entry entry, Dictionary<string, Texture> textures, Shader shader, int id )
	{
		if ( entry.Material is not { IsValid: true } material || entry.Program.Textures.Any( t => textures[t] is null ) ) return false;
		if ( entry.Program is not GBufferProgram program )
		{
			material.Shader = shader;
			entry.Bind( material, entry.Program.Textures.Select( t => textures[t] ).ToArray() );
			material.Set( "g_flProgram", (float)id );
			return true;
		}
		if ( program.Textures.Where( ( t, i ) => FrostbiteTextureLoader.Arrays.ContainsKey( (Mount, t) ) != program.Arrays[i] ).Any() ) return false;
		material.Shader = shader;
		for ( int i = 0; i < program.Textures.Length; i++ )
		{
			// An array is read by its index; the material keeps the texture itself too, so it stays loaded.
			var texture = textures[program.Textures[i]];
			material.Set( program.TextureName( i ), texture );
			if ( program.Arrays[i] ) material.Set( program.ArrayIndexName( i ), (float)texture.Index );
		}
		material.Set( "g_flProgram", (float)id );
		// A colour map named as if its alpha cut it out can hold something else there, a rock's height say.
		// What's scattered over the ground says itself what's cut out of it.
		if ( program.Solid || entry.Shader == FrostbiteMaterials.ScatterShaderPath && program.Kill >= 0 ) material.Set( "g_flAlphaTest", 0f );
		material.Set( "g_flProgramLuminance", program.Glow is null ? Luminance : 1 );
		material.Set( "g_flProgramGlow", program.Glow is null ? 0 : 1 );
		// A movie's picture is its glow outright, which no colour of the material's scales.
		if ( program.Glow?.Textures.Any( MoviePlanes.Has ) == true ) material.Set( "g_vEmission", Vector4.One );
		return true;
	}

	// A renderer keeps the shaders its materials had when it was made: those drawing a moved material are made again.
	void Redraw( HashSet<Material> moved )
	{
		if ( moved.Count == 0 ) return;
		var uses = new Dictionary<Model, bool>();
		foreach ( var renderer in Scene.GetAllComponents<ModelRenderer>().ToList() )
		{
			if ( renderer.Model is not { } model || !renderer.Enabled ) continue;
			if ( !uses.TryGetValue( model, out bool drawn ) ) uses[model] = drawn = model.Materials.Any( moved.Contains );
			if ( !drawn ) continue;
			renderer.Enabled = false;
			renderer.Enabled = true;
		}
		foreach ( var cover in Scene.GetAllComponents<FrostbiteGroundCover>() ) cover.Redraw( moved );
	}

	const string ProgramInclude = "#include \"frostbite/frostbite_program.hlsl\"";

	// The shader's own source with the programs compiled in (frostbite_program.hlsl reads them), each pass given only the
	// functions it runs. They're written out as they are: a macro of many lines takes the engine's preprocessor far
	// longer than the compile itself.
	static string Source( string shaderPath, List<(string Program, string Kill)> programs )
	{
		if ( !FileSystem.Mounted.FileExists( shaderPath ) ) return null;
		var source = FileSystem.Mounted.ReadAllText( shaderPath );
		int at = source.IndexOf( ProgramInclude, StringComparison.Ordinal );
		if ( at < 0 ) return null;
		var text = new StringBuilder( source, 0, at, source.Length );
		text.Append( "#define FROSTBITE_PROGRAMS\n#include \"frostbite/frostbite_program_inputs.hlsl\"\n#if ( S_MODE_DEPTH )\n" );
		Functions( text, "Kill", "RunKill", programs.Select( p => p.Kill ).ToList() );
		text.Append( "#else\n" );
		Functions( text, "Program", "RunMaterial", programs.Select( p => p.Program ).ToList() );
		text.Append( "#endif\n" );
		return text.Append( source, at, source.Length - at ).ToString();
	}

	// Functions of one kind, numbered, and the one that runs the one asked for. A program that has none of the kind is null.
	static void Functions( StringBuilder text, string kind, string run, List<string> functions )
	{
		for ( int id = 0; id < functions.Count; id++ )
			if ( functions[id] is { } function ) text.Append( function.Replace( $"void {kind}(", $"void {kind}{id}(" ) ).Append( '\n' );
		text.Append( $"void {run}( int id, float i[24], inout float o[15] )\n{{\n\tswitch ( id )\n\t{{\n" );
		for ( int id = 0; id < functions.Count; id++ )
			if ( functions[id] is not null ) text.Append( $"\t\tcase {id}: {kind}{id}( i, o ); break;\n" );
		text.Append( "\t\tdefault: break;\n\t}\n}\n" );
	}

	static ulong Hash( string text )
	{
		ulong h = 14695981039346656037;
		foreach ( var c in text ) h = (h ^ c) * 1099511628211;
		return h;
	}

	void ShowStatus()
	{
		var (status, detail, progress) = (_begun < ShownAfter ? "" : _status, _detail, _progress);
		// With no shaders to see to, how much of the level is in.
		if ( string.IsNullOrEmpty( status ) && Components.Get<FrostbiteStreaming>() is { Done: false } streaming )
			(status, detail, progress) = (streaming.Status, "", streaming.Progress);
		if ( string.IsNullOrEmpty( status ) )
		{
			if ( _screen.IsValid() ) _screen.Destroy();
			_screen = null;
			_card = null;
			return;
		}
		if ( !_screen.IsValid() )
		{
			_screen = new GameObject( true, "Frostbite shader progress" ) { NetworkMode = NetworkMode.Never };
			_screen.Flags |= GameObjectFlags.NotSaved;
			_screen.AddComponent<ScreenPanel>().ZIndex = 200;
			_card = null;
		}
		if ( _card is null && _screen.GetComponent<ScreenPanel>()?.GetPanel() is { } root ) BuildCard( root );
		if ( _card is null ) return;
		_title.Text = status;
		_subtitle.Text = detail;
		_spinner.Style.Set( "transform", $"rotate( {RealTime.Now * 300 % 360:F1}deg )" );
		_bar.Style.Width = Length.Percent( Math.Clamp( progress, 0, 1 ) * 100 );
		// Faded while the mouse is over it, to show what's behind; it takes no input, so it's the box that's checked.
		float target = _card.Box.Rect.IsInside( Mouse.Position ) ? HoveredOpacity : 1;
		_opacity = MathX.Approach( _opacity, target, RealTime.Delta * 6 );
		_card.Style.Opacity = _opacity;
	}

	const float HoveredOpacity = 0.15f;
	float _opacity = 1;

	// A dark glass card at the top left: what it's doing and how far through, what it's on below, a turning ring,
	// and a thin bar along its foot for the whole.
	void BuildCard( Panel root )
	{
		_card = root.Add.Panel();
		_card.Style.Set( "position: absolute; left: 28px; top: 28px; width: 420px; padding: 14px 18px 16px 20px;"
			+ " background-color: rgba( 16, 18, 24, 0.78 ); backdrop-filter: blur( 12px ); border-radius: 14px;"
			+ " border: 1px solid rgba( 255, 255, 255, 0.08 ); box-shadow: 0px 8px 24px rgba( 0, 0, 0, 0.45 );"
			+ " flex-direction: row; align-items: center; pointer-events: none; overflow: hidden;" );
		var text = _card.Add.Panel();
		text.Style.Set( "flex-direction: column; flex-grow: 1; overflow: hidden; margin-right: 16px;" );
		_title = text.AddChild<Label>();
		_title.Style.Set( "font-size: 17px; font-weight: 600; color: rgba( 255, 255, 255, 0.95 ); white-space: nowrap;" );
		_subtitle = text.AddChild<Label>();
		_subtitle.Style.Set( "font-size: 12px; color: rgba( 255, 255, 255, 0.5 ); margin-top: 3px; white-space: nowrap; text-overflow: ellipsis; overflow: hidden;" );
		_spinner = _card.Add.Panel();
		_spinner.Style.Set( "width: 26px; height: 26px; flex-shrink: 0; border-radius: 13px; border-width: 3px;"
			+ " border-color: rgba( 255, 255, 255, 0.12 ); border-top-color: #5aa9ff;" );
		var track = _card.Add.Panel();
		track.Style.Set( "position: absolute; left: 0px; right: 0px; bottom: 0px; height: 3px; background-color: rgba( 255, 255, 255, 0.06 );" );
		_bar = track.Add.Panel();
		_bar.Style.Set( "height: 100%; width: 0%; background-color: #5aa9ff;" );
	}
}
