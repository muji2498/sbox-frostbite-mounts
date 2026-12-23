using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Dxbc;
using Frostbite.Resources;

namespace Frostbite.Fb2017;

/// <summary>
/// The render database of the level being shown, and the passes its meshes' sections are drawn with.
/// </summary>
public sealed class LevelRenderDatabase
{
	readonly AssetDatabase _db;
	readonly object _lock = new();
	string _level;
	RvmDatabase _database;
	// Whether each surface is blended over what's behind it.
	readonly ConcurrentDictionary<Guid, bool> _blended = new();

	LevelRenderDatabase( AssetDatabase db ) => _db = db;

	public static LevelRenderDatabase Of( AssetDatabase db ) => db.Extension( d => new LevelRenderDatabase( d ) );

	/// <summary>Opens a level's database in place of the last one's: they're tens of megabytes each.</summary>
	public void Load( string level )
	{
		lock ( _lock )
		{
			if ( _level == level ) return;
			(_level, _database) = (level, null);
			_blended.Clear();
			var name = $"{level}/rvmdatabase_dx11rvmdatabase";
			if ( !_db.Res.TryGetValue( name, out var res ) ) return;
			try
			{
				var watch = System.Diagnostics.Stopwatch.StartNew();
				_database = RvmDatabase.Read( _db.GetResData( res ), res.ResMeta );
				_db.Log?.Invoke( $"Read {name}: {_database.Surfaces.Count} surfaces ({watch.ElapsedMilliseconds} ms)" );
			}
			catch ( Exception e ) { _db.Log?.Invoke( $"Couldn't read {name}: {e.Message}" ); }
		}
	}

	/// <summary>
	/// The surface's shaders, to be read when its program is made; null when the level has none for it, or when it's
	/// blended over what's behind it and <paramref name="blended"/> doesn't ask for those, or the other way about.
	/// </summary>
	public SurfaceShader Shader( ShaderBlockDepot depot, int section, MeshSetSection mesh, bool blended )
	{
		RvmDatabase database;
		lock ( _lock ) database = _database;
		var surface = depot.SurfaceShader( 0, section );
		if ( database is null || !database.Surfaces.Contains( surface ) ) return null;
		if ( _blended.GetOrAdd( surface, _ => Blends( Read( database, depot, section, surface, mesh ) ) ) != blended ) return null;
		return new SurfaceShader( () => Read( database, depot, section, surface, mesh ) );
	}

	SurfaceShader.Source Read( RvmDatabase database, ShaderBlockDepot depot, int section, Guid surface, MeshSetSection mesh )
	{
		var parameters = new Dictionary<ulong, ShaderBlockDepot.Parameter>();
		foreach ( var p in depot.GetTextureParams( 0, section ).Concat( depot.GetParams( 0, section ) ) ) parameters.TryAdd( p.Key, p );

		// A surface has a shader for each way its level may light it and each detail it's drawn at. What they give of the
		// surface itself is alike, those reading the most textures at full detail and the shortest with the least lighting.
		// Each is for vertices laid out one way: those for its mesh's, the fullest first.
		bool painted = MeshDecoder.HasColors( mesh );
		var elements = mesh.Elements.Where( e => e.Usage != 0 ).DistinctBy( e => (e.StreamIndex, e.Offset) ).ToDictionary( e => ((int)e.StreamIndex, (int)e.Offset) );
		var shaders = database.PixelShaders( surface ).OrderByDescending( s => s.Layout.Count ).ToList();
		if ( shaders.Where( s => s.Layout.Count > 0 && s.Layout.All( e => elements.ContainsKey( (e.Stream, e.Offset) ) ) ).ToList() is { Count: > 0 } fitting ) shaders = fitting;
		var drawn = shaders.DistinctBy( s => Code( s.Code ) ).Select( s => Pass( s, parameters, mesh ) )
			.Select( p => (Pass: p, Targets: p.Read() is { } code ? Targets( code ) : 0) ).ToList();
		// One that moves its vertices by more than their bones is for this mesh only where nothing else is.
		var suited = drawn.Where( p => p.Pass.Inputs?.Suits == true ).Select( p => p.Targets ).ToHashSet();
		drawn.RemoveAll( p => p.Pass.Inputs?.Suits == false && suited.Contains( p.Targets ) );
		// One that writes its depth beside its light is drawn after what's opaque: a decal if it's also blended into the
		// G-buffer, else something clear.
		bool late = drawn.Any( p => p.Targets is (Light | Depth) or (Light | Behind | Depth) ), laid = drawn.Any( p => p.Targets == GBuffer && TurnsOntoFaces( p.Pass ) );
		var passes = new List<SurfacePass>();
		if ( late || laid ) Take( GBuffer, Fb2017GBuffer.ReadDecal, false );
		Take( GBuffer, Fb2017GBuffer.Read, false );
		// One laid into its level's terrain can't be drawn with it: it's what it is on its own.
		Take( GBuffer, Fb2017GBuffer.Read, true );
		if ( painted ) Take( GBuffer, Fb2017GBuffer.ReadPainted, true );
		if ( passes.Count == 0 )
			foreach ( int targets in new[] { Light | Behind | Depth, Light | Depth, Light | Behind, Light } ) Take( targets, Fb2017GBuffer.ReadLit, true );
		var key = string.Join( ";", parameters.Values.OrderBy( p => p.Key ).Select( p => $"{p.Key:x}={Convert.ToHexString( p.Value )}" ) );
		return new SurfaceShader.Source( $"{surface} {painted} {string.Join( " ", elements.Values.Select( e => $"{e.Usage}:{e.Format}@{e.StreamIndex}:{e.Offset}" ) )} {key}", passes, null, null );

		void Take( int targets, GBufferReader reader, bool alone )
		{
			var of = drawn.Where( p => p.Targets == targets ).Select( p => p.Pass ).OrderBy( p => p.Code.Length ).ToList();
			int textures = of.Select( p => p.Textures.Count ).DefaultIfEmpty().Max();
			passes.AddRange( of.Where( p => p.Textures.Count == textures ).Take( Tried )
				.Select( p => new SurfacePass { Code = p.Code, Inputs = p.Inputs, Textures = p.Textures, Variables = p.Variables, Targets = reader, Alone = alone } ) );
		}
	}

	const int Tried = 8;

	// Where a shader finds the turns onto the six faces of a cube.
	const int ViewSlot = 2, FacesAt = 0x120;

	// The targets a pass writes, as bits: the light it returns, how much shows of what's behind, its depth; or the four
	// of the G-buffer.
	const int Light = 1, Behind = 2, Depth = 4, GBuffer = 15;

	// None for one that packs what its surface is into a target of whole numbers, as foliage does: that isn't light.
	static int Targets( Sm4Shader shader )
	{
		var targets = shader.Outputs.Where( o => o.Name == "SV_Target" ).ToList();
		return targets.Any( o => o.Integer ) ? 0 : targets.Aggregate( 0, ( all, o ) => all | 1 << o.Index );
	}

	// Whether a pass turns its normal onto the cube face of what's already drawn, as what's blended over it must.
	static bool TurnsOntoFaces( SurfacePass pass ) => pass.Read()?.Instructions.Any( i => i.Operands.Any( o => o.Type == Sm4OperandType.ConstantBuffer
		&& o.Index[0].Offset == ViewSlot && o.Index[1] is { Relative: not null, Offset: >= FacesAt / 16 and < FacesAt / 16 + 3 } ) ) ?? false;

	// As the first of its passes that can be read has it.
	static bool Blends( SurfaceShader.Source source )
	{
		foreach ( var pass in source.Passes )
		{
			// Only the G-buffer's own way of drawing is never blended.
			if ( pass.Targets == Fb2017GBuffer.Read ) return false;
			var shader = pass.Read();
			var e = Sm4Expressions.Read( shader, name => shader.Variables.First( v => v.Name == name ).Default, pass.Alone ? pass.Textures.ContainsKey : null, pass.Inputs );
			if ( e.Failure is null && pass.Targets( e, out _ ) is { } targets ) return targets.Blended;
		}
		return false;
	}

	// A compiled shader's own checksum.
	static (ulong, ulong) Code( byte[] code ) => (BitConverter.ToUInt64( code, 4 ), BitConverter.ToUInt64( code, 12 ));

	SurfacePass Pass( RvmDatabase.PixelShader shader, Dictionary<ulong, ShaderBlockDepot.Parameter> parameters, MeshSetSection mesh )
	{
		var pass = new SurfacePass { Code = shader.Code, Inputs = SurfaceInputs.Read( shader.Vertex, Uses( shader, mesh ) ) };
		// Reflections of a place are the level's to give.
		var code = Sm4Shader.Read( shader.Code, 0 );
		var cubes = code?.Cubes;
		foreach ( var (register, key) in shader.Textures )
			if ( cubes?.Contains( register ) != true && parameters.TryGetValue( key, out var p ) && p.IsTexture && _db.TextureByInstanceGuid.TryGetValue( p.TextureGuid, out var name ) ) pass.Textures[register] = name;
		foreach ( var c in shader.Constants )
		{
			float[] value = c.Source switch
			{
				// Light leaves the shader as its files give it.
				RvmDatabase.Source.Exposure => new[] { 1f, 1f, 1f, 1f },
				RvmDatabase.Source.Parameter => Floats( parameters.TryGetValue( c.Parameter, out var p ) ? p.Value : c.Default ),
				_ => null,
			};
			var name = c.Source switch
			{
				RvmDatabase.Source.CameraPosition => Sm4Expressions.CameraName,
				RvmDatabase.Source.Time => Sm4Expressions.TimeName,
				_ => $"cb{c.Buffer}+{c.Offset}",
			};
			pass.Variables.Add( (c.Buffer, name, c.Offset, c.Size, value) );
		}
		// What the engine binds itself: the turns onto a cube's faces; the sun, for a pass that lights its surface; and for
		// one that leaves that to the G-buffer, which way round its triangles are.
		if ( code is not null && Targets( code ) == GBuffer ) pass.Variables.Add( (0, "facing", 0, 4, new[] { 1f }) );
		else
		{
			pass.Variables.Add( (0, Sm4Expressions.SunName, 0, 16, null) );
			pass.Variables.Add( (0, Sm4Expressions.SunColorName, 16, 16, null) );
		}
		pass.Variables.Add( (ViewSlot, Sm4Expressions.FacesName, FacesAt, 288, null) );
		return pass;
	}

	// What each component of a shader's vertices is, by where its mesh keeps it.
	static Dictionary<(int, int), (VertexUse, int)> Uses( RvmDatabase.PixelShader shader, MeshSetSection mesh )
	{
		var uses = new Dictionary<(int, int), (VertexUse, int)>();
		foreach ( var (index, stream, offset, size) in shader.Layout )
			for ( int c = 0; c < 4; c++ )
			{
				int at = offset + c * size;
				var holds = mesh.Elements.Where( e => e.Usage != 0 && e.StreamIndex == stream && e.Offset <= at ).OrderByDescending( e => e.Offset ).FirstOrDefault();
				if ( holds.Usage != 0 ) uses[(index, c)] = (MeshDecoder.UseOf( holds.Usage ), (at - holds.Offset) / MeshDecoder.ComponentSize( holds.Format ));
			}
		return uses;
	}

	// A value as its constant buffer holds it; one smaller than a float is a switch.
	static float[] Floats( byte[] value )
	{
		if ( value is null ) return null;
		if ( value.Length < 4 ) return new[] { value.Any( b => b != 0 ) ? 1f : 0f };
		var floats = new float[value.Length / 4];
		for ( int i = 0; i < floats.Length; i++ ) floats[i] = BitConverter.ToSingle( value, i * 4 );
		return floats;
	}
}
