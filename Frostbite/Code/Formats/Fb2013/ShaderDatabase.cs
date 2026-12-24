using Frostbite.Dxbc;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Frostbite.Fb2013;

/// <summary>
/// A level's compiled shader database.
/// </summary>
public sealed class ShaderDatabase
{
	public Dictionary<uint, List<string>> Textures { get; } = new();
	public Dictionary<uint, Dictionary<string, Vector4>> Vectors { get; } = new();

	// The main pass writes the G-buffer: unlit, four targets, no lightmap. A mesh scattered over the ground may write its
	// normal and albedo alone, two targets.
	public Dictionary<uint, SurfacePass> Passes { get; } = new();

	// What each graph's passes are, for surveys: their targets, "lightmap", "emission", "decal", "veil", "no textures named".
	public Dictionary<uint, HashSet<string>> Kinds { get; } = new();

	// The emission pass adds a surface's glow on top of its lit colour: one target, its alpha written as 0.
	public Dictionary<uint, SurfacePass> Emissions { get; } = new();

	// The decal pass blends a surface into the G-buffer under what's already there (a film of water, a puddle): its
	// normal and albedo targets only, their alpha the coverage. Kept for graphs with no main pass.
	public Dictionary<uint, SurfacePass> Decals { get; } = new();

	// The veil pass draws a surface over the lit scene with light of its own (smoke on a distant card): one target, its
	// alpha the coverage. Kept for graphs with nothing in the G-buffer.
	public Dictionary<uint, SurfacePass> Veils { get; } = new();

	// The pass that draws a terrain's layers, and the decals over them, into what its ground is drawn from: three targets.
	public Dictionary<uint, SurfacePass> Grounds { get; } = new();

	// Textures sampled by a large share of the level's shaders: its snow, frost, dirt and destruction overlays.
	public HashSet<string> Shared { get; } = new();

	// The textures the engine gives every shader for the level's movie, by the plane of its picture each is.
	static readonly Dictionary<string, string> MovieTextures = new( StringComparer.Ordinal )
	{
		["texture_g_yChannel"] = Video.MoviePlanes.Brightness,
		["texture_g_crChannel"] = Video.MoviePlanes.Red,
		["texture_g_cbChannel"] = Video.MoviePlanes.Blue,
	};

	const int SolutionSize = 80, LookupSize = 32, TextureEntrySize = 152, TextureNameSize = 136, ParameterEntrySize = 60, ParameterNameSize = 32;

	public static uint Hash( string shaderGraphName )
	{
		uint h = 5381;
		foreach ( var c in shaderGraphName.ToLowerInvariant() ) h = (h * 33) ^ c;
		return h;
	}

	public static ShaderDatabase Read( byte[] data )
	{
		var db = new ShaderDatabase();
		var blockLists = FindBlockLists( data );
		var tables = FindTables( data );
		var useCount = new Dictionary<string, HashSet<uint>>();
		var pixelShaders = ShaderRuns( data, 0 );
		var vertexShaders = ShaderRuns( data, 1 );
		var vertices = new Dictionary<(int Database, long Shader, long Block), long>();
		var passes = new Dictionary<uint, Dictionary<(int Database, long Shader, long Block), int>>();
		var gbuffer = new Dictionary<(int, long), (int Targets, bool Lightmap)>();
		var glows = new Dictionary<uint, Dictionary<(int Database, long Shader, long Block), int>>();
		var glowing = new Dictionary<(int, long), bool>();
		var decals = new Dictionary<uint, Dictionary<(int Database, long Shader, long Block), int>>();
		var blending = new Dictionary<(int, long), bool>();
		var veils = new Dictionary<uint, Dictionary<(int Database, long Shader, long Block), int>>();
		var grounds = new Dictionary<uint, Dictionary<(int Database, long Shader, long Block), int>>();
		var scattered = new Dictionary<uint, Dictionary<(int Database, long Shader, long Block), int>>();
		var scattering = new Dictionary<(int, long), bool>();

		for ( int t = 0; t < tables.Count && t < blockLists.Count; t++ )
		{
			var blocks = blockLists[t];
			var (solutions, lookups, count) = tables[t];
			var blockTextures = new Dictionary<long, List<string>>();
			for ( int i = 0; i < count; i++ )
			{
				uint hash = U32( data, lookups + i * LookupSize );
				long block = (long)BinaryPrimitives.ReadUInt64LittleEndian( data.AsSpan( solutions + i * SolutionSize + 72 ) );
				if ( block < 0 || block >= blocks.Count ) continue;
				if ( !blockTextures.TryGetValue( block, out var textures ) ) blockTextures[block] = textures = BlockTextures( data, blocks[(int)block] );
				// A preset graph's block names no textures: its pixel shader samples the mesh's own maps.
				bool named = textures.Count > 0;

				long ps = (long)BinaryPrimitives.ReadUInt64LittleEndian( data.AsSpan( solutions + i * SolutionSize + 32 ) );
				if ( t < pixelShaders.Count && ps >= 0 && ps < pixelShaders[t].Count )
				{
					long vs = (long)BinaryPrimitives.ReadUInt64LittleEndian( data.AsSpan( solutions + i * SolutionSize + 24 ) );
					vertices.TryAdd( (t, ps, block), vs );
					if ( !gbuffer.TryGetValue( (t, ps), out var kind ) )
					{
						var peek = Dxbc.Sm4Shader.Peek( data, pixelShaders[t][(int)ps] );
						gbuffer[(t, ps)] = kind = peek is null ? (0, false)
							: (peek.Outputs.Count( o => o.Name == "SV_Target" ), peek.Textures.Any( x => x.Name.StartsWith( "texture_lightMap", StringComparison.Ordinal ) ));
					}
					if ( !db.Kinds.TryGetValue( hash, out var kinds ) ) db.Kinds[hash] = kinds = new();
					kinds.Add( $"{kind.Targets} targets{(kind.Lightmap ? " lightmap" : "")}" );
					if ( !named ) kinds.Add( "no textures named" );
					bool main = kind.Targets == 4 && !kind.Lightmap;
					if ( main )
					{
						if ( !passes.TryGetValue( hash, out var uses ) ) passes[hash] = uses = new();
						uses[(t, ps, block)] = uses.GetValueOrDefault( (t, ps, block) ) + 1;
					}

					else if ( kind.Targets == 3 )
					{
						if ( !grounds.TryGetValue( hash, out var uses ) ) grounds[hash] = uses = new();
						uses[(t, ps, block)] = uses.GetValueOrDefault( (t, ps, block) ) + 1;
					}
					else if ( kind.Targets == 2 && Scatters( t, vs ) )
					{
						if ( !scattered.TryGetValue( hash, out var uses ) ) scattered[hash] = uses = new();
						uses[(t, ps, block)] = uses.GetValueOrDefault( (t, ps, block) ) + 1;
					}
					else if ( named )
					{
						if ( !glowing.TryGetValue( (t, ps), out bool glow ) )
							glowing[(t, ps)] = glow = IsEmissionPass( data, pixelShaders[t][(int)ps] );
						if ( glow )
						{
							kinds.Add( "emission" );
							if ( !glows.TryGetValue( hash, out var uses ) ) glows[hash] = uses = new();
							uses[(t, ps, block)] = uses.GetValueOrDefault( (t, ps, block) ) + 1;
						}
						else
						{
							if ( !blending.TryGetValue( (t, ps), out bool blend ) )
								blending[(t, ps)] = blend = IsDecalPass( data, pixelShaders[t][(int)ps] );
							if ( blend )
							{
								kinds.Add( "decal" );
								if ( !decals.TryGetValue( hash, out var uses ) ) decals[hash] = uses = new();
								uses[(t, ps, block)] = uses.GetValueOrDefault( (t, ps, block) ) + 1;
							}
							else if ( kind.Targets == 1 && !kind.Lightmap )
							{
								if ( !veils.TryGetValue( hash, out var uses ) ) veils[hash] = uses = new();
								uses[(t, ps, block)] = uses.GetValueOrDefault( (t, ps, block) ) + 1;
							}
						}
					}
				}
				if ( !named ) continue;

				if ( !db.Vectors.TryGetValue( hash, out var vectors ) ) db.Vectors[hash] = vectors = new( StringComparer.OrdinalIgnoreCase );
				foreach ( var (name, value) in BlockVectors( data, blocks[(int)block] ) ) vectors.TryAdd( name, value );

				// The pass with the most textures first, then anything only other passes use.
				if ( !db.Textures.TryGetValue( hash, out var list ) ) db.Textures[hash] = list = new List<string>();
				if ( textures.Count > list.Count ) list.InsertRange( 0, textures.Where( x => !list.Contains( x ) ) );
				else list.AddRange( textures.Where( x => !list.Contains( x ) ) );

				foreach ( var texture in textures )
				{
					if ( !useCount.TryGetValue( texture, out var users ) ) useCount[texture] = users = new HashSet<uint>();
					users.Add( hash );
				}
			}
		}

		// Whether a vertex shader is one that places a mesh scattered over the ground, which the wind sways.
		bool Scatters( int database, long shader )
		{
			if ( database >= vertexShaders.Count || shader < 0 || shader >= vertexShaders[database].Count ) return false;
			if ( scattering.TryGetValue( (database, shader), out bool known ) ) return known;
			return scattering[(database, shader)] = Sm4Shader.Peek( data, vertexShaders[database][(int)shader] )?.Variables.Any( v => v.Name == "windParams" ) == true;
		}

		SurfacePass MostUsed( Dictionary<(int Database, long Shader, long Block), int> uses, GBufferReader targets )
		{
			var (t, ps, block) = uses.OrderByDescending( u => u.Value ).First().Key;
			int at = pixelShaders[t][(int)ps];
			var pass = new SurfacePass { Targets = targets, Code = data.AsSpan( at, Sm4Shader.SizeOf( data, at ) ).ToArray() };
			foreach ( var (register, name, _) in BlockTextureRegisters( data, blockLists[t][(int)block] ) ) pass.Textures[(int)(register & 0xFF)] = name;
			foreach ( var (register, _, name) in Sm4Shader.Peek( data, at )?.Textures ?? new() )
			{
				if ( MovieTextures.TryGetValue( name, out var plane ) ) pass.Textures.TryAdd( register, plane );
				pass.ReadsGround |= Fb2013GBuffer.IsGround( name );
			}
			foreach ( var (name, value) in BlockVectors( data, blockLists[t][(int)block] ) ) pass.Vectors.TryAdd( name, value );
			// A terrain's decal says what its vertices are. What the engine keeps of the ground under it, craters say, is taken to be empty.
			long vs = vertices[(t, ps, block)];
			bool scatters = Scatters( t, vs );
			if ( !scatters && t < vertexShaders.Count && vs >= 0 && vs < vertexShaders[t].Count ) pass.Inputs = TerrainDecalReader.Inputs( data, vertexShaders[t][(int)vs] );
			pass.Alone = pass.Told = pass.Inputs is not null;
			if ( scatters )
			{
				int from = vertexShaders[t][(int)vs];
				pass.Inputs = SurfaceInputs.ReadFaded( data.AsSpan( from, Sm4Shader.SizeOf( data, from ) ).ToArray(), "fadeNearFar" );
				pass.Unseen = GBufferProgram.DropsAll( pass );
			}
			if ( pass.Alone && targets == Fb2013GBuffer.ReadVeil && Dxbc.Sm4Shader.Peek( data, at ).Variables.Any( v => Fb2013GBuffer.EvenLight.ContainsKey( v.Name ) ) )
			{
				pass.Targets = Fb2013GBuffer.ReadLit;
				foreach ( var (name, value) in Fb2013GBuffer.EvenLight ) pass.Vectors[name] = value;
			}
			return pass;
		}
		foreach ( var (hash, uses) in glows )
		{
			var pass = db.Emissions[hash] = MostUsed( uses, Fb2013GBuffer.ReadGlow );
			if ( pass.ShowsMovie ) pass.Targets = Fb2013GBuffer.ReadPicture;
		}
		foreach ( var (hash, uses) in passes )
		{
			db.Passes[hash] = MostUsed( uses, Fb2013GBuffer.Read );
			if ( db.Passes[hash].ReadsGround ) db.Passes[hash].Targets = Fb2013GBuffer.ReadOn( Fb2013GBuffer.PlainGround );
			db.Passes[hash].Glow = db.Emissions.GetValueOrDefault( hash );
		}
		foreach ( var (hash, uses) in scattered )
		{
			if ( db.Passes.ContainsKey( hash ) ) continue;
			// The game's lower settings leave some of its textures out.
			int Reads( (int Database, long Shader, long Block) use ) => Dxbc.Sm4Shader.Peek( data, pixelShaders[use.Database][(int)use.Shader] ).Textures.Count;
			int most = uses.Keys.Max( Reads );
			db.Passes[hash] = MostUsed( uses.Where( u => Reads( u.Key ) == most ).ToDictionary(), Fb2013GBuffer.ReadOn( Fb2013GBuffer.PlainGround ) );
		}
		foreach ( var (hash, uses) in grounds ) db.Grounds[hash] = MostUsed( uses, Fb2013GBuffer.ReadGround );
		foreach ( var (hash, uses) in decals ) if ( !db.Passes.ContainsKey( hash ) ) db.Decals[hash] = MostUsed( uses, Fb2013GBuffer.Read );
		foreach ( var (hash, uses) in veils )
		{
			if ( db.Passes.ContainsKey( hash ) || db.Decals.ContainsKey( hash ) ) continue;
			var veil = MostUsed( uses, Fb2013GBuffer.ReadVeil );
			// One its level lights in some of its passes is lit, whatever the rest do. A terrain's decal is read either way.
			if ( !veil.Alone && !uses.GroupBy( u => (u.Key.Database, u.Key.Shader) ).All( g => IsVeil( MostUsed( g.ToDictionary(), Fb2013GBuffer.ReadVeil ) ) ) ) continue;
			db.Veils[hash] = veil;
			db.Kinds[hash].Add( "veil" );
		}

		// Overlays are sampled by a large share of a level's shaders; a base map by a few dozen at most.
		int threshold = Math.Max( 30, db.Textures.Count / 8 );
		foreach ( var (texture, users) in useCount )
			if ( users.Count > threshold ) db.Shared.Add( texture );
		return db;
	}

	// One colour target whose alpha is only ever written as 0: what the pass adds is light, not a surface to blend.
	static bool IsEmissionPass( byte[] data, int at )
	{
		var peek = Dxbc.Sm4Shader.Peek( data, at );
		if ( peek is null || peek.Outputs.Count( o => o.Name == "SV_Target" ) != 1 || peek.Outputs.Count != 1 ) return false;
		var shader = Dxbc.Sm4Shader.Read( data, at );
		if ( shader is null ) return false;
		bool zeroAlpha = false;
		foreach ( var ins in shader.Instructions )
		{
			if ( ins.Operands is not { Length: > 1 } || ins.Operands[0].Type != Dxbc.Sm4OperandType.Output || (ins.Operands[0].Mask & 8) == 0 ) continue;
			var source = ins.Operands[1];
			if ( ins.Op != Dxbc.Sm4Op.Mov || source.Type != Dxbc.Sm4OperandType.Immediate32 || source.Immediate[^1] != 0 ) return false;
			zeroAlpha = true;
		}
		return zeroAlpha;
	}

	// Two targets with textures to read, their alpha written as something other than a constant.
	static bool IsDecalPass( byte[] data, int at )
	{
		var peek = Dxbc.Sm4Shader.Peek( data, at );
		if ( peek is null || peek.Outputs.Count != 2 || peek.Outputs.Any( o => o.Name != "SV_Target" ) || peek.Textures.Count == 0 ) return false;
		var shader = Dxbc.Sm4Shader.Read( data, at );
		if ( shader is null ) return false;
		foreach ( var ins in shader.Instructions )
		{
			if ( ins.Operands is not { Length: > 1 } || ins.Operands[0].Type != Dxbc.Sm4OperandType.Output || (ins.Operands[0].Mask & 8) == 0 ) continue;
			if ( ins.Op != Dxbc.Sm4Op.Mov || ins.Operands[1].Type != Dxbc.Sm4OperandType.Immediate32 ) return true;
		}
		return false;
	}

	// Drawn by its own textures alone: one that reads others or the sun is lit by its level.
	static bool IsVeil( SurfacePass pass )
	{
		if ( pass.Read() is not { } shader || shader.Textures.Count == 0 || shader.Textures.Any( t => !pass.Textures.ContainsKey( t.Register ) ) ) return false;
		var e = Dxbc.Sm4Expressions.Read( shader, _ => null );
		return e.Failure is null && Fb2013GBuffer.ReadVeil( e, out _ ) is not null
			&& !e.Reach( e.Outputs[0] ).Any( x => e.Nodes[x] is { Op: Dxbc.ScalarOp.Unknown } or { Op: Dxbc.ScalarOp.Input, Register: <= Dxbc.Sm4Expressions.SunRegister } );
	}

	public static List<(int Database, int Solution)> SolutionsOf( byte[] data, uint graphHash )
	{
		var result = new List<(int, int)>();
		var tables = FindTables( data );
		for ( int t = 0; t < tables.Count; t++ )
		{
			var (solutions, lookups, count) = tables[t];
			for ( int i = 0; i < count; i++ )
				if ( U32( data, lookups + i * LookupSize ) == graphHash ) result.Add( (t, solutions + i * SolutionSize) );
		}
		return result;
	}

	// Shaders follow the parameter blocks: vertex shaders (each with an input layout blob) then pixel shaders.
	public static List<List<int>> ShaderRuns( byte[] data, int stage )
	{
		var runs = new List<List<int>>();
		bool inRun = false;
		int at = 0;
		while ( at < data.Length )
		{
			int hit = data.AsSpan( at ).IndexOf( "DXBC"u8 );
			if ( hit < 0 ) break;
			at += hit;
			int size = at + 28 <= data.Length ? (int)U32( data, at + 24 ) : 0;
			int kind = Dxbc.Sm4Shader.StageOf( data, at );
			if ( kind == stage )
			{
				if ( !inRun ) runs.Add( new List<int>() );
				runs[^1].Add( at );
				inRun = true;
			}
			else if ( kind >= 0 ) inRun = false;
			at += size > 32 && at + size <= data.Length ? size : 4;
		}
		return runs;
	}

	public static int BlockOffset( byte[] data, int database, int block )
	{
		var lists = FindBlockLists( data );
		return database < lists.Count && block >= 0 && block < lists[database].Count ? lists[database][block] : -1;
	}

	public static List<(long Register, string Name, uint Hash)> BlockTextureRegisters( byte[] data, int database, int block )
	{
		var lists = FindBlockLists( data );
		if ( database >= lists.Count || block < 0 || block >= lists[database].Count ) return new();
		return BlockTextureRegisters( data, lists[database][block] );
	}

	static List<(long Register, string Name, uint Hash)> BlockTextureRegisters( byte[] data, int o )
	{
		var result = new List<(long, string, uint)>();
		int end = o + (int)U32( data, o + 24 );
		for ( int q = o + 0x40; q + TextureEntrySize <= end; q += TextureEntrySize )
		{
			var name = data.AsSpan( q + 8, TextureNameSize );
			int len = name.IndexOf( (byte)0 );
			if ( len <= 0 ) break;
			var text = Encoding.ASCII.GetString( name[..len] );
			if ( !text.Contains( '/' ) ) break;
			result.Add( (BinaryPrimitives.ReadInt64LittleEndian( data.AsSpan( q ) ), text.ToLowerInvariant(), U32( data, q + 8 + TextureNameSize )) );
		}
		return result;
	}

	// Each database's parameter blocks: a block count, then that many chained blocks.
	static List<List<int>> FindBlockLists( byte[] data )
	{
		var lists = new List<List<int>>();
		// A block starts u64 size, u64 0x40: find those, then check the chain.
		ReadOnlySpan<byte> pattern = stackalloc byte[] { 0x40, 0, 0, 0, 0, 0, 0, 0 };
		int from = 0;
		while ( from < data.Length )
		{
			int hit = data.AsSpan( from ).IndexOf( pattern );
			if ( hit < 0 ) break;
			int first = from + hit - 8;
			from += hit + 1;
			if ( first < 8 || U32( data, first - 8 ) != 4 ) continue;
			int count = (int)U32( data, first - 4 );
			if ( count <= 0 || count > 200000 ) continue;

			var blocks = new List<int>( count );
			int o = first;
			for ( int i = 0; i < count && IsBlock( data, o ); i++ )
			{
				blocks.Add( o );
				o += (int)U32( data, o );
			}
			if ( blocks.Count != count ) continue;
			lists.Add( blocks );
			from = o;
		}
		return lists;
	}

	static bool IsBlock( byte[] data, int o )
	{
		if ( o < 0 || o + 0x40 > data.Length ) return false;
		uint size = U32( data, o );
		return size >= 0x40 && o + size <= data.Length && U32( data, o + 4 ) == 0 && U32( data, o + 8 ) == 0x40 && U32( data, o + 24 ) <= size;
	}

	// Each database's tables: u32 n, n solutions, u32 n, n lookups.
	static List<(int Solutions, int Lookups, int Count)> FindTables( byte[] data )
	{
		var tables = new List<(int, int, int)>();
		// Solutions keep 12 zero bytes at 12 and unused shader stages (0xFF) at 40; walk back to the run's start.
		ReadOnlySpan<byte> unused = stackalloc byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF };
		int from = 0;
		while ( from < data.Length )
		{
			int hit = data.AsSpan( from ).IndexOf( unused );
			if ( hit < 0 ) break;
			int entry = from + hit - 40;
			from += hit + 1;
			if ( !IsSolution( data, entry ) ) continue;

			int start = entry;
			while ( IsSolution( data, start - SolutionSize ) ) start -= SolutionSize;
			for ( int s = start; s <= entry; s += SolutionSize )
			{
				int count = s >= 4 ? (int)U32( data, s - 4 ) : -1;
				long end = s + (long)count * SolutionSize;
				if ( count <= 0 || end + 4 + (long)count * LookupSize > data.Length || U32( data, (int)end ) != count ) continue;
				tables.Add( (s, (int)end + 4, count) );
				from = (int)end + 4 + count * LookupSize;
				break;
			}
		}
		return tables;
	}

	static bool IsSolution( byte[] data, int o ) => o >= 4 && o + SolutionSize <= data.Length && data.AsSpan( o + 12, 12 ).IndexOfAnyExcept( (byte)0 ) < 0;

	static List<string> BlockTextures( byte[] data, int block )
	{
		var list = new List<string>();
		int end = block + (int)U32( data, block + 24 );
		for ( int q = block + 0x40; q + TextureEntrySize <= end; q += TextureEntrySize )
		{
			var name = data.AsSpan( q + 8, TextureNameSize );
			int len = name.IndexOf( (byte)0 );
			if ( len <= 0 ) break;
			var text = Encoding.ASCII.GetString( name[..len] );
			if ( !text.Contains( '/' ) ) break;
			list.Add( text.ToLowerInvariant() );
		}
		return list;
	}

	static IEnumerable<(string Name, Vector4 Value)> BlockVectors( byte[] data, int block )
	{
		int start = block + (int)U32( data, block + 24 ), end = block + (int)U32( data, block + 32 );
		if ( end > block + (int)U32( data, block ) ) yield break;
		for ( int q = start; q + ParameterEntrySize <= end; q += ParameterEntrySize )
		{
			var name = data.AsSpan( q, ParameterNameSize );
			int len = name.IndexOf( (byte)0 );
			if ( len <= 0 || name[..len].IndexOfAnyExceptInRange( (byte)0x20, (byte)0x7E ) >= 0 ) yield break;
			var text = Encoding.ASCII.GetString( name[..len] );
			if ( U32( data, q + ParameterNameSize ) != Hash( text ) ) yield break;
			int o = q + ParameterNameSize + 12;
			yield return (text, new( F32( data, o ), F32( data, o + 4 ), F32( data, o + 8 ), F32( data, o + 12 ) ));
		}
	}

	static float F32( byte[] data, int o ) => BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( o ) );

	static uint U32( byte[] data, int o ) => BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( o ) );
}
