using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using FrostbiteMounts;
using Sandbox;

namespace Editor;

public enum FrostbiteBakeMethod
{
	/// <summary>
	/// The sun and bright lamps baked into one lightmap shared by the play area's big meshes, and light probes for the rest.
	/// </summary>
	Lightmap,

	/// <summary>
	/// A DDGI probe grid over the play area: the sun and lamps stay live, and the probes add their bounce. No texture to share, so any size of level bakes.
	/// </summary>
	IndirectLight,
}

public sealed class FrostbiteBakeSettings
{
	[Property] public FrostbiteBakeMethod Method { get; set; } = FrostbiteBakeMethod.IndirectLight;

	/// <summary>
	/// Rays a luxel: Low is quick and noisier, High slow and clean.
	/// </summary>
	[Property, ShowIf( nameof( Method ), FrostbiteBakeMethod.Lightmap )] public BakedLightmap.BakeQuality Quality { get; set; } = BakedLightmap.BakeQuality.Low;

	/// <summary>
	/// The lightmap's widest side. The play area's big meshes share it, so bigger means finer shadows.
	/// </summary>
	[Property, ShowIf( nameof( Method ), FrostbiteBakeMethod.Lightmap )] public BakedLightmap.LightmapSize Size { get; set; } = BakedLightmap.LightmapSize.Size4096;

	/// <summary>
	/// Distance between light probes, in inches.
	/// </summary>
	[Property, Range( 32, 512 ), ShowIf( nameof( Method ), FrostbiteBakeMethod.Lightmap )] public int ProbeSpacing { get; set; } = 128;

	[Property, Range( 0, 8 ), ShowIf( nameof( Method ), FrostbiteBakeMethod.Lightmap )] public int Bounces { get; set; } = 2;

	/// <summary>
	/// The closest the probes are packed: this many across every 1024 inches.
	/// </summary>
	[Property, Range( 1, 16 ), ShowIf( nameof( Method ), FrostbiteBakeMethod.IndirectLight )] public int ProbeDensity { get; set; } = 8;

	/// <summary>
	/// The most probes the play area gets. Each renders the level around it twice, so this sets how long the bake takes; a big level's probes are spread out to fit.
	/// </summary>
	[Property, Range( 1024, 131072 ), ShowIf( nameof( Method ), FrostbiteBakeMethod.IndirectLight )] public int MaxProbes { get; set; } = 16384;
}

public sealed record FrostbiteBakeResult( string Folder, long LoadedMs, long BakedMs, float LuxelSize, string Texture, int Models, int Lightmapped, int BakedLights, int ProbeVolumes, int MissingTextures, Vector3Int IndirectProbes = default );

/// <summary>
/// Bakes mounted Frostbite levels' lighting into the project's assets.
/// </summary>
public static class FrostbiteLightmapBaker
{
	// The coarsest a bake is kept, in units a luxel. Every lightmapped surface shares one texture, so a level too big for it is better lit live.
	public const float CoarsestLuxel = 64;

	public static List<string> Levels()
	{
		var levels = new List<string>();
		foreach ( var info in Sandbox.Mounting.Directory.GetAll().Where( m => m.Mounted ) )
		{
			if ( Sandbox.Mounting.Directory.Get( info.Ident ) is not FrostbiteGameMount mount ) continue;
			foreach ( var loader in mount.Resources.Where( r => r.Type == Sandbox.Mounting.ResourceType.Scene ) )
			{
				var path = loader.Path;
				levels.Add( path.StartsWith( "mount://" ) ? path : $"mount://{mount.Ident}/{path.TrimStart( '/' )}" );
			}
		}
		levels.Sort( StringComparer.OrdinalIgnoreCase );
		return levels;
	}

	public static string MountOf( string path ) => path["mount://".Length..].Split( '/' )[0];
	// A game mode's scene sits below its level's: {level}.scene/{mode}.scene.
	public static string FolderOf( string path )
	{
		var scene = path.EndsWith( ".scene" ) ? path[..^".scene".Length] : path;
		int mode = scene.IndexOf( ".scene/", StringComparison.OrdinalIgnoreCase );
		return mode < 0 ? FrostbiteLightmap.FolderOf( MountOf( path ), scene )
			: FrostbiteLightmap.FolderOf( MountOf( path ), scene[..mode], scene[(mode + ".scene/".Length)..] );
	}

	public static DateTime? BakedAt( string path )
	{
		var manifest = Path.Combine( Project.Current.GetAssetsPath(), FolderOf( path ), "bake.json" );
		return File.Exists( manifest ) ? File.GetLastWriteTime( manifest ) : null;
	}

	// Builds it in a scene of its own, lightmaps its big static meshes in the play area, fills light probes for the rest, and writes the textures and a manifest.
	public static async Task<FrostbiteBakeResult> Bake( string path, FrostbiteBakeSettings settings, Action<string, BakedLightmap> started = null, CancellationToken cancel = default )
	{
		settings ??= new();
		started?.Invoke( "Loading the level", null );
		var file = await ResourceLibrary.LoadAsync<SceneFile>( path );
		await GameTask.MainThread();
		if ( file is null ) throw new Exception( $"No mounted level at {path}." );

		var timer = System.Diagnostics.Stopwatch.StartNew();
		var scene = new Scene();
		FrostbiteLightmap.Suspended = true;
		try
		{
			using ( scene.Push() ) scene.Load( file );
			for ( int i = 0; i < 1200 && scene.IsLoading; i++ )
			{
				cancel.ThrowIfCancellationRequested();
				await Task.Delay( 100 );
				await GameTask.MainThread();
			}
			await FrostbiteStreaming.Finish( scene );
			long loaded = timer.ElapsedMilliseconds;

			var host = scene.GetAllComponents<FrostbiteLightmap>().FirstOrDefault()
				?? throw new Exception( $"{path} has no FrostbiteLightmap: is it a Frostbite level?" );
			var area = host.Area;
			if ( area.Size.Length <= 0 ) throw new Exception( $"{path} has no play area (no spawns) to bake." );

			// Files are overwritten in place rather than deleted first, so the asset system isn't still taking an old texture away as the bake loads the new one.
			var folder = FolderOf( path );
			var disk = Path.Combine( Project.Current.GetAssetsPath(), folder );
			Directory.CreateDirectory( disk );
			var written = new HashSet<string>( StringComparer.OrdinalIgnoreCase ) { "bake.json" };

			Func<string, byte[], string> write = ( name, data ) =>
			{
				var fileName = Path.GetFileName( name );
				var full = Path.Combine( disk, fileName );
				File.WriteAllBytes( full, data );
				written.Add( fileName );
				// A file the asset system hasn't seen yet doesn't load.
				AssetSystem.RegisterFile( full );
				var asset = $"{folder}/{fileName}";
				return asset.EndsWith( "_c" ) ? asset[..^2] : asset;
			};

			if ( settings.Method == FrostbiteBakeMethod.IndirectLight )
			{
				var indirect = await BakeIndirect( scene, area, settings, write, started, cancel );
				File.WriteAllText( Path.Combine( disk, "bake.json" ), Json.Serialize( new FrostbiteBakeManifest { Indirect = indirect.Baked } ) );
				RemoveStale( disk, written );
				return new FrostbiteBakeResult( folder, loaded, indirect.Ms, 0, indirect.Texture, scene.GetAllComponents<ModelRenderer>().Count(), 0, 0, 1,
					new[] { indirect.Baked.Irradiance, indirect.Baked.Distance }.Count( string.IsNullOrEmpty ), indirect.Counts );
			}

			var probes = new GameObject( scene, true, "Light Probes" );
			probes.WorldPosition = area.Center;
			probes.Components.Create<LightProbeVolume>().Bounds = new BBox( area.Mins - area.Center, area.Maxs - area.Center );

			scene.LightingMode = SceneLightingMode.Lightmap;
			var lightmap = scene.Lightmap;
			lightmap.Size = settings.Size;
			lightmap.Quality = settings.Quality;
			lightmap.ProbeSpacing = settings.ProbeSpacing;
			lightmap.Bounces = settings.Bounces;

			// The bake that writes through a callback is internal; the public one saves beside a scene file.
			var bake = typeof( BakedLightmap ).GetMethods( BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public )
				.FirstOrDefault( m => m.Name == "Bake" && m.GetParameters() is { Length: 3 } p && p[0].ParameterType == typeof( Func<string, byte[], string> ) )
				?? throw new Exception( "This engine build's BakedLightmap has no Bake( write, ct, progress ); the baker needs updating." );
			timer.Restart();
			started?.Invoke( "Baking", lightmap );
			// Stopped as soon as it's packed too coarse.
			using var baking = CancellationTokenSource.CreateLinkedTokenSource( cancel );
			float before = lightmap.LuxelSize;
			bool done = false;
			_ = WatchLuxels();
			async Task WatchLuxels()
			{
				while ( !done && !baking.IsCancellationRequested )
				{
					await Task.Delay( 500 );
					if ( lightmap.LuxelSize != before && lightmap.LuxelSize > CoarsestLuxel ) baking.Cancel();
				}
			}
			try
			{
				using ( scene.Push() ) await (Task)bake.Invoke( lightmap, new object[] { write, baking.Token, null } );
			}
			catch ( OperationCanceledException ) when ( !cancel.IsCancellationRequested ) { }
			catch ( InvalidOperationException e ) when ( e.Message.Contains( "doesn't fit" ) )
			{
				Discard( disk );
				throw new Exception( $"{path} has too much surface to lightmap ({e.Message}): it's lit live instead." );
			}
			finally { done = true; }
			await GameTask.MainThread();
			if ( lightmap.LuxelSize > CoarsestLuxel )
			{
				Discard( disk );
				throw new Exception( $"{path} has too much surface to lightmap well: {lightmap.LuxelSize:0} units a luxel, where at most {CoarsestLuxel:0} is kept. It's lit live instead; any old bake was removed." );
			}
			long baked = timer.ElapsedMilliseconds;

			var manifest = new FrostbiteBakeManifest
			{
				LuxelSize = lightmap.LuxelSize,
				Indices = lightmap.Textures?.Indices?.ResourcePath,
				Strengths = lightmap.Textures?.Strengths?.ResourcePath,
				Irradiance = lightmap.Textures?.Irradiance?.ResourcePath,
				Direction = lightmap.Textures?.Direction?.ResourcePath,
			};
			foreach ( var b in scene.GetAllComponents<FrostbiteBaked>() )
			{
				if ( b.Mesh >= 0 && b.Components.Get<ModelRenderer>() is { LightmapOffset: { } offset } renderer )
					manifest.Models.Add( new() { Key = b.Mesh, Model = renderer.Model?.Name, X = offset.x, Y = offset.y } );
				if ( b.Light >= 0 && b.Components.Get<Light>() is { BakeLightIndex: >= 0 } light )
					manifest.Lights.Add( new() { Key = b.Light, Index = light.BakeLightIndex } );
			}
			if ( scene.GetAllComponents<DirectionalLight>().FirstOrDefault() is { BakeLightIndex: >= 0 } sun )
				manifest.Lights.Add( new() { Sun = true, Index = sun.BakeLightIndex } );
			foreach ( var v in scene.GetAllComponents<LightProbeVolume>().Where( v => v.Texture is not null ) )
			{
				var at = v.WorldPosition;
				manifest.Probes.Add( new()
				{
					X = at.x, Y = at.y, Z = at.z,
					Mins = new[] { v.Bounds.Mins.x, v.Bounds.Mins.y, v.Bounds.Mins.z },
					Maxs = new[] { v.Bounds.Maxs.x, v.Bounds.Maxs.y, v.Bounds.Maxs.z },
					Texture = v.Texture?.ResourcePath,
					IndicesTexture = v.IndicesTexture?.ResourcePath,
					ScalarsTexture = v.ScalarsTexture?.ResourcePath,
					AtlasZScale = v.AtlasZScale,
					AtlasZOffset = v.AtlasZOffset,
					Handshake = v.Handshake,
					Priority = v.Priority,
				} );
			}
			File.WriteAllText( Path.Combine( disk, "bake.json" ), Json.Serialize( manifest ) );
			RemoveStale( disk, written );

			return new FrostbiteBakeResult(
				folder, loaded, baked, lightmap.LuxelSize,
				$"{lightmap.Textures?.Irradiance?.Width}x{lightmap.Textures?.Irradiance?.Height}",
				scene.GetAllComponents<ModelRenderer>().Count(), manifest.Models.Count, manifest.Lights.Count, manifest.Probes.Count,
				new[] { manifest.Indices, manifest.Strengths, manifest.Irradiance, manifest.Direction }.Count( string.IsNullOrEmpty )
					+ manifest.Probes.Count( p => p.Texture is null || p.IndicesTexture is null || p.ScalarsTexture is null ) );
		}
		finally
		{
			FrostbiteLightmap.Suspended = false;
			scene.Destroy();
		}
	}

	// The probes no texture is wider than: a probe's distance takes 16 texels across the volume texture.
	const int MostProbesAcross = 128;

	record IndirectBake( FrostbiteBakeManifest.BakedIndirect Baked, Vector3Int Counts, string Texture, long Ms );

	// Fits a DDGI volume to the play area, as dense as MaxProbes allows, moves its probes out of walls, renders and integrates them, and writes their textures.
	// The volume's own bake saves beside an editor scene, which a mounted level doesn't have, so its steps are run here.
	static async Task<IndirectBake> BakeIndirect( Scene scene, BBox area, FrostbiteBakeSettings settings, Func<string, byte[], string> write, Action<string, BakedLightmap> started, CancellationToken cancel )
	{
		scene.LightingMode = SceneLightingMode.IBL;
		var go = new GameObject( scene, true, "Indirect Light" );
		go.WorldPosition = area.Center;
		var volume = go.Components.Create<IndirectLightVolume>( false );
		volume.Bounds = new BBox( area.Mins - area.Center, area.Maxs - area.Center );
		volume.InsideGeometry = IndirectLightVolume.InsideGeometryBehavior.Relocate;
		for ( int density = Math.Max( 1, settings.ProbeDensity ); ; density-- )
		{
			volume.ProbeDensity = density;
			var c = volume.ProbeCounts;
			if ( density == 1 || ((long)c.x * c.y * c.z <= settings.MaxProbes && Math.Max( c.x, Math.Max( c.y, c.z ) ) <= MostProbesAcross) ) break;
		}
		volume.Enabled = true;
		var counts = volume.ProbeCounts;

		var timer = System.Diagnostics.Stopwatch.StartNew();
		started?.Invoke( $"Placing {counts.x * counts.y * counts.z:n0} probes ({counts.x}x{counts.y}x{counts.z}, {1024f / volume.ProbeDensity:0} inches apart)", null );
		await GameTask.MainThread();
		using ( scene.Push() ) volume.ComputeProbeRelocation();
		cancel.ThrowIfCancellationRequested();

		// The probes' renderer is internal: it captures each probe's cube with direct light, then again with that as a bounce.
		const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		var updaterType = typeof( IndirectLightVolume ).Assembly.GetType( "Sandbox.DDGIProbeUpdaterCubemapper" );
		var run = updaterType?.GetMethod( "RunAsync", any );
		var irradianceOf = updaterType?.GetProperty( "GeneratedIrradianceTexture", any );
		var distanceOf = updaterType?.GetProperty( "GeneratedDistanceTexture", any );
		var relocationOf = typeof( IndirectLightVolume ).GetProperty( "GeneratedRelocationTexture", any );
		if ( run is null || irradianceOf is null || distanceOf is null || relocationOf is null )
			throw new Exception( "This engine build's DDGI probe renderer isn't the one the baker drives; the baker needs updating." );

		started?.Invoke( "Rendering probes", null );
		using var updater = (IDisposable)Activator.CreateInstance( updaterType, any, null, new object[] { volume }, null );
		bool finished;
		using ( scene.Push() ) finished = await (Task<bool>)run.Invoke( updater, new object[] { cancel, null } );
		await GameTask.MainThread();
		if ( !finished ) throw new OperationCanceledException();
		Graphics.FlushGPU();

		var irradiance = (Texture)irradianceOf.GetValue( updater );
		var distance = (Texture)distanceOf.GetValue( updater );
		var relocation = (Texture)relocationOf.GetValue( volume );
		var baked = new FrostbiteBakeManifest.BakedIndirect
		{
			X = area.Center.x, Y = area.Center.y, Z = area.Center.z,
			Mins = new[] { volume.Bounds.Mins.x, volume.Bounds.Mins.y, volume.Bounds.Mins.z },
			Maxs = new[] { volume.Bounds.Maxs.x, volume.Bounds.Maxs.y, volume.Bounds.Maxs.z },
			ProbeDensity = volume.ProbeDensity,
			NormalBias = volume.NormalBias,
			ViewBias = volume.ViewBias,
			// The encoding the updater integrates distances in: mean and deviation, normalized.
			BakeVersion = 1,
			// The formats the volume's own bake saves them in.
			Irradiance = write( "indirect_irradiance.vtex_c", irradiance.SaveToVtex( null ) ),
			Distance = write( "indirect_distance.vtex_c", distance.SaveToVtex( ImageFormat.BC6H ) ),
			Relocation = relocation is null ? null : write( "indirect_relocation.vtex_c", relocation.SaveToVtex( ImageFormat.RGBA16161616F ) ),
		};
		return new IndirectBake( baked, counts, $"{irradiance.Width}x{irradiance.Height}x{irradiance.Depth}", timer.ElapsedMilliseconds );
	}

	static void RemoveStale( string disk, HashSet<string> written )
	{
		foreach ( var stale in Directory.GetFiles( disk ).Where( f => !written.Contains( Path.GetFileName( f ) ) ) )
			File.Delete( stale );
	}

	// Removes a level's bake: the bake overwrites the last one's files as it goes, so none is kept whole.
	static void Discard( string disk )
	{
		if ( Directory.Exists( disk ) ) Directory.Delete( disk, true );
	}
}

/// <summary>
/// Picks a mounted level and bakes its lighting.
/// </summary>
public sealed class FrostbiteBakeDialog : Dialog
{
	static FrostbiteBakeDialog open;
	static readonly FrostbiteBakeSettings settings = new();
	static string lastLevel;

	[Menu( "Editor", "Frostbite/Bake Lightmap...", "wb_twilight" )]
	public static void OpenDialog()
	{
		if ( open.IsValid() ) { open.Window.Focus(); return; }
		open = new FrostbiteBakeDialog();
		open.Show();
	}

	readonly ComboBox levelBox;
	readonly Label status;
	readonly Widget bar;
	readonly Button bakeButton, cancelButton;
	CancellationTokenSource cancel;
	BakedLightmap baking;
	string stage;

	FrostbiteBakeDialog()
	{
		Window.WindowTitle = "Bake Frostbite Lightmap";
		Window.Size = new Vector2( 480, 330 );
		Layout = Layout.Column();
		Layout.Margin = 12;
		Layout.Spacing = 8;

		Layout.Add( new Label( "Bakes a mounted level's lighting into Assets/lightmaps/: its sun and placed lights into a lightmap and light probes, " +
			"or their bounce into a grid of indirect light probes. The level uses it the next time it loads." ) { WordWrap = true } );

		var row = Layout.AddRow();
		row.Spacing = 8;
		row.Add( new Label( "Level" ) { FixedWidth = 60 } );
		levelBox = row.Add( new ComboBox( this ), 1 );
		var levels = FrostbiteLightmapBaker.Levels();
		foreach ( var level in levels )
		{
			var path = level;
			levelBox.AddItem( path["mount://".Length..^".scene".Length], null, () => { lastLevel = path; ShowStatus(); } );
		}
		int at = levels.IndexOf( lastLevel );
		if ( at >= 0 ) levelBox.CurrentIndex = at;
		else if ( levels.Count > 0 ) lastLevel = levels[0];

		var sheet = new ControlSheet();
		foreach ( var property in settings.GetSerialized() ) sheet.AddRow( property );
		Layout.Add( sheet );

		status = Layout.Add( new Label( "" ) { WordWrap = true } );
		bar = Layout.Add( new Widget( this ) { FixedHeight = 22, Visible = false } );
		bar.OnPaintOverride = PaintProgress;
		Layout.AddStretchCell();

		var buttons = Layout.AddRow();
		buttons.Spacing = 4;
		buttons.AddStretchCell();
		cancelButton = buttons.Add( new Button( "Cancel", "stop" ) { Visible = false, Clicked = () => cancel?.Cancel() } );
		bakeButton = buttons.Add( new Button.Primary( "Bake", "wb_twilight" ) { Clicked = () => _ = Run() } );
		bakeButton.Enabled = levels.Count > 0;

		if ( levels.Count == 0 ) status.Text = "No Frostbite game is mounted.";
		else ShowStatus();
	}

	void ShowStatus()
	{
		// Picking the first level fires before the label is made; the constructor shows it after.
		if ( status is null ) return;
		var at = FrostbiteLightmapBaker.BakedAt( lastLevel );
		status.Text = at is { } when ? $"Last baked {when:d MMM yyyy, HH:mm}. Baking again replaces it." : "Not baked yet.";
	}

	bool PaintProgress()
	{
		var rect = bar.LocalRect;
		float fraction = baking?.BakeProgress?.Fraction ?? 0;
		string text = baking?.BakeProgress?.Stage ?? stage ?? "";
		var track = new Rect( 0, rect.Height - 4, rect.Width, 4 );
		Paint.SetPen( Theme.Text );
		Paint.SetDefaultFont();
		var percent = Paint.DrawText( rect, baking is null ? "" : $"{fraction:P0}", TextFlag.RightTop );
		Paint.DrawText( rect, Paint.GetElidedText( text, Math.Max( 0, rect.Width - percent.Width - 8 ) ), TextFlag.LeftTop );
		Paint.ClearPen();
		Paint.SetBrush( Theme.ControlBackground );
		Paint.DrawRect( track, 2 );
		Paint.SetBrush( Theme.Primary );
		track.Width *= fraction;
		Paint.DrawRect( track, 2 );
		return true;
	}

	async Task Run()
	{
		if ( cancel is not null ) return;
		cancel = new CancellationTokenSource();
		baking = null;
		stage = "Starting";
		bakeButton.Enabled = levelBox.Enabled = false;
		cancelButton.Visible = bar.Visible = true;
		status.Text = $"Baking {lastLevel}...";

		var level = lastLevel;
		var task = FrostbiteLightmapBaker.Bake( level, settings, ( s, lightmap ) => { stage = s; baking = lightmap; }, cancel.Token );
		while ( !task.IsCompleted )
		{
			if ( bar.IsValid() ) bar.Update();
			await Task.Delay( 100 );
		}
		if ( !this.IsValid() ) return;

		try
		{
			var r = await task;
			var p = r.IndirectProbes;
			if ( p != default )
				status.Text = $"Baked {r.Folder} in {(r.LoadedMs + r.BakedMs) / 1000f:0} s: {p.x * p.y * p.z:n0} indirect light probes ({p.x}x{p.y}x{p.z}), {r.Texture} irradiance." +
					(r.MissingTextures > 0 ? $" {r.MissingTextures} textures are missing: bake again." : " Load the level to see it.");
			else status.Text = $"Baked {r.Folder} in {(r.LoadedMs + r.BakedMs) / 1000f:0} s: {r.Lightmapped:n0} of {r.Models:n0} meshes lightmapped, " +
				$"{r.BakedLights} lights, {r.Texture} at {r.LuxelSize:0.#} in a luxel." +
				(r.MissingTextures > 0 ? $" {r.MissingTextures} textures are missing: bake again." : " Load the level to see it.");
			Log.Info( $"Frostbite: {status.Text}" );
		}
		catch ( Exception e ) when ( e is OperationCanceledException || e.InnerException is OperationCanceledException )
		{
			status.Text = "Cancelled. Some of the level's last bake may have been overwritten; bake again before using it.";
		}
		catch ( Exception e )
		{
			var error = e is TargetInvocationException { InnerException: { } inner } ? inner : e;
			status.Text = $"The bake failed: {error.Message}";
			Log.Warning( $"Frostbite: baking {level} failed: {error}" );
		}
		finally
		{
			cancel = null;
			baking = null;
			bakeButton.Enabled = levelBox.Enabled = true;
			cancelButton.Visible = bar.Visible = false;
		}
	}

	protected override bool OnClose()
	{
		// A bake left running would finish into a folder nobody asked about.
		cancel?.Cancel();
		return base.OnClose();
	}
}
