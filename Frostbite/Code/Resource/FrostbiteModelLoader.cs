using System;
using System.Runtime.InteropServices;
using Frostbite;
using Frostbite.Resources;

namespace FrostbiteMounts;

/// <summary>
/// Converts a Frostbite MeshSet into a model.
/// </summary>
sealed partial class FrostbiteModelLoader( string name ) : ResourceLoader<FrostbiteGameMount>
{
	public string AssetName { get; } = name;
	Func<int, bool> _keep;
	// The parts drawn: those asked for, else all but the ones only damage shows.
	Func<int, bool> _parts;
	FrostbiteGameMount _mount;
	string _path;
	// Rebuilt on a rig, for another model to wear.
	IModelRig _rig;
	// Whether the parts left out of it are shown later, as it breaks.
	bool _whole = true;
	// Collides with its surface: what stays put and has glass in it, whose hull would cover the pane.
	bool _open;
	// Drawn without the panes that stand by themselves where its whole mesh is placed.
	bool _unglazed;
	FrostbiteGameMount Mount => _mount ?? Host;
	GameConventions Conventions => Mount.Database?.Conventions ?? GameConventions.Default;
	string ModelPath => _path ?? Path;
	// The name hash of the object variation it's drawn as; 0 for none.
	uint _variation;

	static readonly System.Collections.Concurrent.ConcurrentDictionary<(string Mount, string Mesh, string Parts), Model> PartModels = new();

	/// <summary>Drops the part models kept for a mount.</summary>
	internal static void Release( string mount )
	{
		foreach ( var key in PartModels.Keys ) if ( key.Mount == mount ) PartModels.TryRemove( key, out _ );
	}


	// A model of some of a composite mesh's parts, or of all but them with except. Built when a level first asks, then kept.
	// Open, it collides with its surface, for one that never becomes a loose body.
	internal static Model Parts( FrostbiteGameMount mount, string mesh, IReadOnlyCollection<int> parts, bool except = false, bool open = false, uint variation = 0 ) =>
		Parts( mount, mesh, parts, except, open, variation, false, null );

	// One of the parts of a mesh that a level places, to take its place along with the others: its panes stand there by themselves already.
	internal static Model PlacedPart( FrostbiteGameMount mount, string mesh, int part, uint variation ) => Parts( mount, mesh, new[] { part }, false, true, variation, true, null );

	// Such parts, read together one by one as they're enumerated, so that they're there at once when they're asked for.
	internal static IEnumerable<Model> PlacedParts( FrostbiteGameMount mount, string mesh, IEnumerable<int> parts, uint variation )
	{
		var shared = new SharedMesh();
		foreach ( int part in parts ) yield return Parts( mount, mesh, new[] { part }, false, true, variation, true, shared );
	}

	// Each of a composite mesh's first parts by itself, read together likewise.
	internal static IEnumerable<Model> PartsOf( FrostbiteGameMount mount, string mesh, int count )
	{
		var shared = new SharedMesh();
		for ( int part = 0; part < count; part++ ) yield return Parts( mount, mesh, new[] { part }, false, false, 0, false, shared );
	}

	// What's been read of a mesh that several models are made of.
	sealed class SharedMesh
	{
		public MeshSet Set;
		public readonly Dictionary<MeshSetLod, byte[]> Buffers = new();
		public readonly Dictionary<MeshSetSection, DecodedSection> Decoded = new();
	}

	SharedMesh _shared;

	static (string Mount, string Mesh, SharedMesh Read) _placing;

	/// <summary>
	/// Keeps what's read of a mesh a level is placing or that's breaking, for its model, its variations and those of its parts
	/// to be made of, until another is; null keeps none.
	/// </summary>
	internal static void Keep( string mount, string mesh )
	{
		if ( mesh is null ) _placing = default;
		else if ( _placing.Mesh != mesh || _placing.Mount != mount ) _placing = (mount, mesh, new());
	}

	SharedMesh Shared => _shared ?? (_placing.Mesh == AssetName && _placing.Mount == Mount.Ident ? _placing.Read : null);

	MeshSet ReadMesh( Frostbite.AssetDatabase db, Frostbite.ResAssetInfo res ) => Shared is { } shared ? shared.Set ??= db.ReadMeshSet( res ) : db.ReadMeshSet( res );

	byte[] BufferOf( Frostbite.AssetDatabase db, MeshSetLod lod )
	{
		if ( Shared is not { } shared ) return db.GetLodBuffer( lod );
		if ( !shared.Buffers.TryGetValue( lod, out var buffer ) ) shared.Buffers[lod] = buffer = db.GetLodBuffer( lod );
		return buffer;
	}

	DecodedSection Decode( Frostbite.AssetDatabase db, byte[] buffer, MeshSetLod lod, MeshSetSection section )
	{
		if ( Shared is not { } shared ) return db.DecodeSection( buffer, lod, section );
		if ( !shared.Decoded.TryGetValue( section, out var decoded ) ) shared.Decoded[section] = decoded = db.DecodeSection( buffer, lod, section );
		return decoded;
	}

	static Model Parts( FrostbiteGameMount mount, string mesh, IReadOnlyCollection<int> parts, bool except, bool open, uint variation, bool unglazed, SharedMesh shared )
	{
		// Nothing is kept for a game that isn't read yet.
		if ( mount.Database is null ) return null;
		var set = parts.ToHashSet();
		var name = (variation != 0 ? $"{variation:x8}" : "") + (open ? "open" : "") + (unglazed ? "unglazed" : "") + (except ? "except" : "") + string.Join( "_", set.Order() );
		var built = PartModels.GetOrAdd( (mount.Ident, mesh, name), key =>
		{
			if ( mount.Database is not { } db || !db.Res.TryGetValue( mesh, out var res ) ) return null;
			var loader = new FrostbiteModelLoader( mesh ) { _mount = mount, _path = $"{mesh}_parts{key.Parts}.vmdl", _keep = p => set.Contains( p ) != except, _whole = except, _open = open, _unglazed = unglazed, _variation = variation, _shared = shared };
			// Nothing to draw builds Model.Error, which doesn't say it's one.
			try { return loader.Build( db, res ) is { IsError: false } model && model != Model.Error ? model : null; }
			catch ( Exception e ) { Log.Warning( $"{mount.Title}: failed to build {mesh}'s parts {key.Parts}: {e.Message}" ); return null; }
		} );
		return built is { IsError: false } && built != Model.Error ? built : null;
	}

	/// <summary>
	/// A mesh as an object variation that gives it other shaders draws it. Built when a level first asks, then kept; null
	/// for no variation.
	/// </summary>
	internal static Model Variation( FrostbiteGameMount mount, string mesh, uint variation )
	{
		if ( variation == 0 || mount.Database is null ) return null;
		return PartModels.GetOrAdd( (mount.Ident, mesh, $"variation{variation:x8}"), key =>
		{
			if ( mount.Database is not { } db || !db.Res.TryGetValue( mesh, out var res ) ) return null;
			var loader = new FrostbiteModelLoader( mesh ) { _mount = mount, _path = $"{VariationName( mesh, variation )}.vmdl", _variation = variation };
			try { return loader.Build( db, res ) is { IsError: false } model && model != Model.Error ? model : null; }
			catch ( Exception e ) { Log.Warning( $"{mount.Title}: failed to build {mesh}'s variation {variation:x8}: {e.Message}" ); return null; }
		} );
	}

	/// <summary>What a mesh's model and its glass go by, drawn as an object variation.</summary>
	internal static string VariationName( string mesh, uint variation ) => variation == 0 ? mesh : $"{mesh}_variation{variation:x8}";

	/// <summary>A mesh rebuilt on a rig for another model to wear, at its own path.</summary>
	internal static FrostbiteModelLoader Rigged( string mesh, string path, IModelRig rig ) => new( mesh ) { _path = path, _rig = rig };

	// Frostbite units are meters, s&box units are inches.
	internal const float Scale = 39.3701f;

	[StructLayout( LayoutKind.Sequential )]
	internal struct ModelVertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 TexCoord;
		// The second UV set, or the first again.
		[VertexLayout.TexCoord( 1 )] public Vector2 TexCoord2;
		// Each surface to itself, for a mesh's part of a lightmap.
		[VertexLayout.TexCoord( 2 )] public Vector2 LightmapUv;
		[VertexLayout.Color] public Color32 Color;
		[VertexLayout.BlendIndices] public Color32 BlendIndices;
		[VertexLayout.BlendWeight] public Color32 BlendWeights;
	}

	// Blend indices are bytes on the GPU, so only the first 256 bones can carry weights.
	const int MaxSkinBones = 256;

	// Static meshes bigger than this (inches) collide with their surface: a hull would seal their doorways.
	const float ConcaveCollisionSize = 40f;

	protected override object Load() => LiveResources.Get( Path, Read );

	Model Read()
	{
		var db = Host.Database;
		if ( db is null || !db.Res.TryGetValue( AssetName, out var res ) )
			return Model.Error;

		try
		{
			return Build( db, res );
		}
		catch ( Exception e )
		{
			Log.Warning( $"{Host.Title}: failed to load model {AssetName}: {e.Message}" );
			return Model.Error;
		}
	}

	// Frostbite is right-handed with +Y up and characters facing +Z. s&box: +X forward, +Y left, +Z up. A pure rotation, no mirroring.
	internal static Vector3 ConvertPosition( Vector3 v ) => new Vector3( v.z, v.x, v.y ) * Scale;
	internal static Vector3 ConvertDirection( Vector3 v ) => new Vector3( v.z, v.x, v.y );
	internal static Vector3 ToGamePosition( Vector3 v ) => new Vector3( v.y, v.z, v.x ) / Scale;

	Model Build( Frostbite.AssetDatabase db, Frostbite.ResAssetInfo res )
	{
		long t = System.Diagnostics.Stopwatch.GetTimestamp();
		var meshSet = ReadMesh( db, res );
		if ( meshSet.Lods.Count == 0 ) return Model.Error;

		var lod = meshSet.Lods[0];
		var buffer = BufferOf( db, lod );
		if ( buffer is null ) return Model.Error;
		_parts = _keep ?? (Frostbite.Levels.DamageParts.Of( db, AssetName ) is { Count: > 0 } damaged ? p => !damaged.Contains( p ) : null);

		// What sways in the wind is only there to bump into by its solid parts (a trunk, not its leaves' cut-out cards).
		var wiggle = MeshWiggle.Of( db, AssetName );
		using var materialScope = FrostbiteMaterials.BuildScope();
		var materials = new FrostbiteMaterials( Mount, db, AssetName, _variation ) { Foliage = wiggle is not null };
		var builder = Model.Builder.WithName( ModelPath );

		// Window glass, by the shader the game draws it with (not a gun's: its sights are lenses).
		var graphs = !GameConventions.Under( AssetName, Conventions.NoShaderGraphRoots ) ? GlassShaders.GraphsOf( db, AssetName, _variation ) : Array.Empty<string>();
		// A part's glass breaks with its part instead.
		bool breaks = Conventions.BreakableGlass && IsLevelMesh( AssetName ) && _keep is null;
		var standing = _unglazed ? FrostbiteGlass.Panes.GetValueOrDefault( (Mount.Ident, VariationName( AssetName, _variation )) ) : null;
		var panes = new List<GlassPane>();
		// A mesh with no shader on any of its sections only casts shadows: a light blocker, a shadow proxy.
		bool shadowOnly = OnlyCastsShadows( db, AssetName, lod, _variation );

		// Decode every drawable section up front so we know which bones are used.
		var sections = new List<(int Index, MeshSetSection Section, DecodedSection Decoded)>();
		for ( int s = 0; s < lod.Sections.Count; s++ )
		{
			var section = lod.Sections[s];

			// Unnamed sections are depth/shadow-only geometry; only triangle lists are supported.
			if ( string.IsNullOrEmpty( section.MaterialName ) || section.PrimitiveCount == 0 || section.VertexCount == 0 || !section.IsTriangles )
				continue;
			// Cracks drawn over a damaged pane: panes here break whole.
			if ( GlassShaders.Of( Conventions.ShaderWords, graphs, section.MaterialId ) == GlassShaders.Kind.Cracks )
				continue;
			if ( shadowOnly )
				continue;

			var decoded = Decode( db, buffer, lod, section );
			if ( _parts is not null && (decoded = MeshDecoder.KeepParts( decoded, _parts )) is null )
			{
				if ( _whole ) materials.Foresee( section, s, GlassShaders.Of( Conventions.ShaderWords, graphs, section.MaterialId ) == GlassShaders.Kind.Pane );
				continue;
			}
			decoded = SheetOnSecondUv( decoded, graphs, section.MaterialId );
			sections.Add( (s, section, decoded) );
		}

		LoadProfile.Add( "mesh read", t );
		Skeleton skeleton = null;
		int[] skinBone = null;
		Dictionary<int, int> holders = null;
		Frostbite.Ant.AntClip pieceClip = null;
		var fit = meshSet.Type == MeshType.Skinned ? new SkeletonFit( lod, sections.Select( x => x.Decoded ).ToList() ) : null;
		if ( fit is { MaxBone: >= 0 and var maxUsedBone } )
		{
			// A worn mesh hangs on its rig's skeleton, whatever else has as many bones.
			if ( _rig is not null ) skeleton = _rig.SkeletonFor( db, maxUsedBone );
			// A level piece animated in place has its own skeleton and clip beside it.
			else (skeleton, pieceClip) = PieceAnimation( db, Mount.Ident, AssetName, maxUsedBone );
			skeleton ??= db.FindSkeleton( AssetName, meshSet, fit );
			if ( skeleton is not null )
			{
				if ( !(_rig is not null && _rig.AddBones( builder, skeleton, ConvertPosition, ConvertRotation )) )
					AddBones( builder, skeleton );
				skinBone = SkinBoneRemap( skeleton );
				holders = fit.Holders( skeleton, ProceduralBones.Drivers( db, AssetName, skeleton.BoneCount ) );
			}
			else
			{
				Log.Trace( $"{Mount.Title}: no skeleton found for {AssetName} ({meshSet.BoneCount} bones), importing as static" );
			}
		}

		var lodGroup = MeshLodGroup.Of( db, AssetName );
		var lodDistances = skeleton is null && pieceClip is null && !shadowOnly && meshSet.Lods.Count > 1 ? lodGroup.Distances : Array.Empty<float>();
		bool withLods = lodDistances.Length > 0;
		var materialOf = new Dictionary<int, Material>();
		var paneMaterials = new HashSet<int>();

		var collisionPoints = new List<Vector3>();
		var meshPoints = new List<Vector3>();
		var meshIndices = new List<int>();
		var allBounds = new BBox( Vector3.Zero, Vector3.Zero );
		bool hasBounds = false, drawn = false;

		foreach ( var (s, section, decoded) in sections )
		{
			int count = decoded.Positions.Length;
			var vertices = new ModelVertex[count];
			bool skinned = skinBone is not null && decoded.BoneIndices is not null;

			var mins = new Vector3( float.MaxValue );
			var maxs = new Vector3( float.MinValue );

			for ( int i = 0; i < count; i++ )
			{
				var p = ConvertPosition( decoded.Positions[i] );
				mins = Vector3.Min( mins, p );
				maxs = Vector3.Max( maxs, p );

				var n = decoded.Normals is null ? Vector3.Up : ConvertDirection( decoded.Normals[i] );
				var tan = decoded.Tangents is null ? new Vector4( 1, 0, 0, 1 ) : decoded.Tangents[i];
				var tangent = ConvertDirection( new Vector3( tan.x, tan.y, tan.z ) );

				vertices[i] = new ModelVertex
				{
					Position = p,
					Normal = n.Normal,
					Tangent = new Vector4( tangent.Normal, tan.w ),
					TexCoord = decoded.TexCoords0 is null ? Vector2.Zero : new Vector2( decoded.TexCoords0[i].x, decoded.TexCoords0[i].y ),
					TexCoord2 = (decoded.TexCoords1 ?? decoded.TexCoords0) is { } uv2 ? new Vector2( uv2[i].x, uv2[i].y ) : Vector2.Zero,
					LightmapUv = decoded.LightmapUvs is { } own ? own[i] : Vector2.Zero,
					Color = VertexColor( decoded.Colors, i ),
					BlendWeights = new Color32( 255, 0, 0, 0 ),
				};

				if ( skinned )
				{
					int o = i * 4;
					byte B( int k )
					{
						int bone = decoded.BoneIndices[o + k];
						// Procedural bones aren't in the skeleton asset; a real one holds what's theirs instead.
						if ( (bone & DecodedSection.ProceduralBone) != 0 ) bone = holders.GetValueOrDefault( bone & ~DecodedSection.ProceduralBone );
						return (byte)skinBone[bone < skeleton.BoneCount ? bone : 0];
					}
					vertices[i].BlendIndices = new Color32( B( 0 ), B( 1 ), B( 2 ), B( 3 ) );
					vertices[i].BlendWeights = new Color32(
						decoded.BoneWeights[o], decoded.BoneWeights[o + 1], decoded.BoneWeights[o + 2], decoded.BoneWeights[o + 3] );
				}
			}

			var indices = decoded.Indices;

			var bounds = new BBox( mins, maxs );
			allBounds = hasBounds ? allBounds.AddBBox( bounds ) : bounds;
			hasBounds = true;

			t = System.Diagnostics.Stopwatch.GetTimestamp();
			// See-through and breakable up to a storefront's width: wider is a building's facade.
			var glass = GlassShaders.Of( Conventions.ShaderWords, graphs, section.MaterialId );
			bool clear = glass == GlassShaders.Kind.Pane && Math.Max( bounds.Size.x, Math.Max( bounds.Size.y, bounds.Size.z ) ) <= FrostbiteGlass.Largest;
			var made = materials.Create( $"{ModelPath}/{section.MaterialName}_{s}", section, s, clear, glass == GlassShaders.Kind.Pane && !clear );
			bool leaves = materials.IsLeaves( made );
			var material = Shadow( CutOut( made, graphs, section.MaterialId ), graphs, section.MaterialId, bounds );
			if ( wiggle is { } sway )
				material?.Set( "g_vWiggle", new Vector4( sway.Wind, sway.Speed, sway.Bend, decoded.Colors is null ? 0 : 1 ) );
			materialOf.TryAdd( section.MaterialId, material );
			LoadProfile.Add( "materials", t ); t = System.Diagnostics.Stopwatch.GetTimestamp();

			// Its panes come out of the model, each its own.
			if ( breaks && clear && skeleton is null && pieceClip is null )
			{
				paneMaterials.Add( section.MaterialId );
				indices = TakePanes( material, vertices, indices, panes );
				if ( indices.Length == 0 ) continue;
			}
			else if ( standing is not null && glass == GlassShaders.Kind.Pane )
			{
				indices = LeavePanes( vertices, indices, standing, panes );
				if ( indices.Length == 0 ) continue;
			}
			drawn = true;

			var mesh = new Mesh( material ) { Bounds = bounds };
			mesh.CreateVertexBuffer( count, vertices.AsSpan() );
			mesh.CreateIndexBuffer( indices.Length, indices.AsSpan() );
			if ( withLods ) builder.AddMesh( mesh, 0 );
			else builder.AddMesh( mesh );
			LoadProfile.Add( "mesh buffers", t );

			// What only casts shadows (a level's shadow shell over its interiors, say) isn't there to bump into.
			if ( ShadowShaders.Of( Conventions.ShaderWords, graphs, section.MaterialId ) ) continue;
			builder.AddTraceMesh( vertices, indices );
			if ( leaves ) continue;

			// The whole surface, for meshes too big for a hull; a skinned one's as it's bound. A gun's sight glass is left out, a window's isn't.
			if ( !(materials.IsWeapon && FrostbiteMaterials.IsLens( section.MaterialName )) )
			{
				int baseIndex = meshPoints.Count;
				for ( int i = 0; i < count; i++ ) meshPoints.Add( vertices[i].Position );
				foreach ( var index in indices ) meshIndices.Add( baseIndex + index );
			}

			// Sparse sample of points for the physics hull.
			int step = Math.Max( 1, count / 512 );
			for ( int i = 0; i < count; i += step )
				collisionPoints.Add( vertices[i].Position );
		}

		if ( !hasBounds || _unglazed && !drawn )
			return Model.Error;
		// All panes: a model needs a mesh, or the engine draws its error in its place.
		if ( !drawn && panes.Count > 0 )
		{
			var empty = Empty( panes[0].Material, allBounds );
			if ( withLods ) builder.AddMesh( empty, 0 );
			else builder.AddMesh( empty );
		}

		t = System.Diagnostics.Stopwatch.GetTimestamp();
		// Characters get a ragdoll; everything else the shapes the game has for it, or without them its surface or a single hull.
		// Worn, it moves and collides as its wearer does.
		if ( _rig is not null ) return materialScope.Anchor( builder.Create() );
		bool ragdoll = skeleton is not null && pieceClip is null &&
			FrostbiteRagdoll.TryBuild( builder, skeleton, sections.Select( x => x.Decoded ).ToList(), ConvertPosition, ConvertRotation );

		// A hull would seal doors and windows: anything static over ~1m collides with its own surface.
		// A prop gets a hull however big: a moving body's triangle mesh can't hit the level's.
		var size = allBounds.Size;
		float across = Math.Max( size.x, Math.Max( size.y, size.z ) );
		// A skinned piece bigger than any prop (a tower's ring of breakable windows, say) is level, not a body: its hull would fill the floor it wraps.
		bool prop = across <= FrostbiteProps.LargestProp && Frostbite.Levels.DamageParts.HasHealth( db, AssetName );
		bool level = skeleton is null || across > FrostbiteProps.LargestProp;
		bool surface = level && (_open || across > ConcaveCollisionSize && !prop);
		if ( !ragdoll && level && AddGameCollision( db, builder, allBounds, surface, wiggle is not null, panes ) ) { }
		else if ( !ragdoll && surface && meshIndices.Count >= 3 )
			builder.AddCollisionMesh( meshPoints, meshIndices );
		else if ( !ragdoll && collisionPoints.Count >= 4 )
			builder.AddCollisionHull( collisionPoints );

		if ( _keep is not null ) { }
		else if ( panes.Count > 0 ) FrostbiteGlass.Panes[(Mount.Ident, VariationName( AssetName, _variation ))] = panes.ToArray();
		else FrostbiteGlass.Panes.TryRemove( (Mount.Ident, VariationName( AssetName, _variation )), out _ );

		if ( pieceClip is not null ) AddPieceClip( builder, skeleton, pieceClip );

		int lods = 1;
		if ( withLods )
		{
			t = System.Diagnostics.Stopwatch.GetTimestamp();
			lods = AddLods( db, meshSet, builder, materials, materialOf, paneMaterials, graphs, lodDistances );
			LoadProfile.Add( "lods", t );
		}
		var switches = lods > 1 ? lodDistances.Take( lods - 1 ).Select( d => d * Scale ).ToArray() : Array.Empty<float>();
		if ( switches.Length > 0 || lodGroup.CullScreenArea > 0 ) FrostbiteLods.Groups[ModelPath] = new( switches, lodGroup.CullScreenArea );
		else FrostbiteLods.Groups.TryRemove( ModelPath, out _ );

		var model = materialScope.Anchor( builder.Create() );
		LoadProfile.Add( "collision + create", t );
		return model;
	}

	// A static mesh's lower levels of detail, each on its own level of the model (up to s&box's 8).
	int AddLods( Frostbite.AssetDatabase db, MeshSet meshSet, ModelBuilder builder, FrostbiteMaterials materials,
		Dictionary<int, Material> materialOf, HashSet<int> paneMaterials, string[] graphs, float[] distances )
	{
		int count = Math.Min( Math.Min( meshSet.Lods.Count, distances.Length + 1 ), 8 );
		for ( int level = 1; level < count; level++ )
		{
			var lod = meshSet.Lods[level];
			var buffer = BufferOf( db, lod );
			if ( buffer is null ) return level;
			for ( int s = 0; s < lod.Sections.Count; s++ )
			{
				var section = lod.Sections[s];
				if ( string.IsNullOrEmpty( section.MaterialName ) || section.PrimitiveCount == 0 || section.VertexCount == 0 || !section.IsTriangles )
					continue;
				if ( paneMaterials.Contains( section.MaterialId ) || GlassShaders.Of( Conventions.ShaderWords, graphs, section.MaterialId ) == GlassShaders.Kind.Cracks )
					continue;

				var decoded = Decode( db, buffer, lod, section );
				if ( _parts is not null && (decoded = MeshDecoder.KeepParts( decoded, _parts )) is null ) continue;
				decoded = SheetOnSecondUv( decoded, graphs, section.MaterialId );
				var vertices = StaticVertices( decoded, out var bounds );

				if ( !materialOf.TryGetValue( section.MaterialId, out var material ) )
					materialOf[section.MaterialId] = material = CutOut( materials.Create( $"{ModelPath}/{section.MaterialName}_lod{level}_{s}", section, s, false, false ), graphs, section.MaterialId );
				var mesh = new Mesh( material ) { Bounds = bounds };
				mesh.CreateVertexBuffer( vertices.Length, vertices.AsSpan() );
				mesh.CreateIndexBuffer( decoded.Indices.Length, decoded.Indices.AsSpan() );
				builder.AddMesh( mesh, level );
			}
			// Where the engine's own choice would put it, if nothing sets it.
			builder.WithLodDistance( level, distances[level - 1] * Scale );
		}
		return count;
	}

	// A section's vertices, held by no bone.
	static ModelVertex[] StaticVertices( DecodedSection decoded, out BBox bounds )
	{
		var vertices = new ModelVertex[decoded.Positions.Length];
		var mins = new Vector3( float.MaxValue );
		var maxs = new Vector3( float.MinValue );
		for ( int i = 0; i < vertices.Length; i++ )
		{
			var p = ConvertPosition( decoded.Positions[i] );
			mins = Vector3.Min( mins, p );
			maxs = Vector3.Max( maxs, p );
			var normal = decoded.Normals is null ? Vector3.Up : ConvertDirection( decoded.Normals[i] );
			var tan = decoded.Tangents is null ? new Vector4( 1, 0, 0, 1 ) : decoded.Tangents[i];
			var tangent = ConvertDirection( new Vector3( tan.x, tan.y, tan.z ) );
			vertices[i] = new ModelVertex
			{
				Position = p,
				Normal = normal.Normal,
				Tangent = new Vector4( tangent.Normal, tan.w ),
				TexCoord = decoded.TexCoords0 is null ? Vector2.Zero : new Vector2( decoded.TexCoords0[i].x, decoded.TexCoords0[i].y ),
				TexCoord2 = (decoded.TexCoords1 ?? decoded.TexCoords0) is { } uv2 ? new Vector2( uv2[i].x, uv2[i].y ) : Vector2.Zero,
				LightmapUv = decoded.LightmapUvs is { } own ? own[i] : Vector2.Zero,
				Color = VertexColor( decoded.Colors, i ),
				BlendWeights = new Color32( 255, 0, 0, 0 ),
			};
		}
		bounds = new BBox( mins, maxs );
		return vertices;
	}

	// A mesh placed in levels whose glass breaks: not held, worn or driven, already broken glass, or debris.
	bool IsLevelMesh( string assetName ) =>
		!GameConventions.Under( assetName, Conventions.UnbreakableGlassRoots )
		&& !FileNameOf( assetName ).Contains( "shards", StringComparison.OrdinalIgnoreCase ) && !FileNameOf( assetName ).Contains( "decal", StringComparison.OrdinalIgnoreCase )
		&& !FileNameOf( assetName ).Contains( "debris", StringComparison.OrdinalIgnoreCase );

	static string FileNameOf( string assetName ) => assetName[(assetName.LastIndexOf( '/' ) + 1)..];

	// A mesh that shows nothing, for a model that's only as big as it says.
	static Mesh Empty( Material material, BBox bounds )
	{
		var mesh = new Mesh( material ) { Bounds = bounds };
		var middle = new ModelVertex { Position = bounds.Center, Normal = Vector3.Up, Tangent = new Vector4( 1, 0, 0, 1 ) };
		mesh.CreateVertexBuffer( 3, new[] { middle, middle, middle }.AsSpan() );
		mesh.CreateIndexBuffer( 3, new[] { 0, 1, 2 }.AsSpan() );
		return mesh;
	}

	// Takes a glass section's panes out; a section of more than the mesh has room for is left whole.
	int[] TakePanes( Material material, ModelVertex[] vertices, int[] indices, List<GlassPane> panes )
	{
		var pieces = FrostbiteGlass.Pieces( vertices, indices );
		var small = new List<List<int>>();
		var kept = new List<int>();
		foreach ( var piece in pieces )
		{
			var size = BoundsOf( vertices, indices, piece ).Size;
			// The two biggest sides of its box; the third is its thickness.
			var sides = new[] { size.x, size.y, size.z };
			Array.Sort( sides );
			if ( sides[2] <= FrostbiteGlass.Largest && sides[1] >= FrostbiteGlass.Smallest ) small.Add( piece );
			else kept.AddRange( piece );
		}
		if ( small.Count == 0 || panes.Count + small.Count > FrostbiteGlass.MostPanes ) return indices;

		foreach ( var piece in small )
		{
			if ( FrostbiteGlass.Build( $"{ModelPath}/glass{panes.Count}", material, vertices, indices, piece ) is { } pane ) panes.Add( pane );
			else kept.AddRange( piece );
		}
		return Only( indices, kept );
	}

	// Leaves the panes that stand by themselves out of a glass section, and lists them.
	static int[] LeavePanes( ModelVertex[] vertices, int[] indices, GlassPane[] standing, List<GlassPane> panes )
	{
		var kept = new List<int>();
		foreach ( var piece in FrostbiteGlass.Pieces( vertices, indices ) )
		{
			var bounds = BoundsOf( vertices, indices, piece );
			if ( standing.FirstOrDefault( p => p.Model.Bounds.Mins.Distance( bounds.Mins ) < SamePane && p.Model.Bounds.Maxs.Distance( bounds.Maxs ) < SamePane ) is { } pane ) panes.Add( pane );
			else kept.AddRange( piece );
		}
		return Only( indices, kept );
	}

	// How far apart, in inches, the corners of a pane read twice can be.
	const float SamePane = 0.1f;

	static BBox BoundsOf( ModelVertex[] vertices, int[] indices, List<int> triangles ) =>
		BBox.FromPoints( triangles.SelectMany( t => new[] { vertices[indices[t * 3]].Position, vertices[indices[t * 3 + 1]].Position, vertices[indices[t * 3 + 2]].Position } ) );

	// Some of a section's triangles, in their order.
	static int[] Only( int[] indices, List<int> kept )
	{
		kept.Sort();
		var rest = new int[kept.Count * 3];
		for ( int i = 0; i < kept.Count; i++ )
			for ( int k = 0; k < 3; k++ ) rest[i * 3 + k] = indices[kept[i] * 3 + k];
		return rest;
	}

	internal static Rotation ConvertRotation( BoneTransform t )
	{
		// Re-express the bone basis in s&box axes: local X = forward, local Z = up.
		var forward = ConvertDirection( t.Forward );
		var up = ConvertDirection( t.Up );
		if ( forward.LengthSquared < 1e-8f || up.LengthSquared < 1e-8f ) return Rotation.Identity;
		return Rotation.LookAt( forward.Normal, up.Normal );
	}

	internal const string PieceClipName = "piece";
	internal static readonly System.Collections.Concurrent.ConcurrentDictionary<(string Host, string Mesh), string> PieceSets = new();

	// Its skeleton ("{x}_skeleton") sits beside its mesh, or beside a set shared by many meshes ("{x}_anim"); the set holds one clip.
	static (Skeleton, Frostbite.Ant.AntClip) PieceAnimation( Frostbite.AssetDatabase db, string host, string mesh, int maxUsedBone )
	{
		var stem = mesh.EndsWith( "_animation_mesh", StringComparison.OrdinalIgnoreCase ) ? mesh[..^"_animation_mesh".Length]
			: mesh.EndsWith( "_mesh", StringComparison.OrdinalIgnoreCase ) ? mesh[..^"_mesh".Length] : null;
		if ( stem is null ) return default;
		string named = PieceSets.GetValueOrDefault( (host, mesh) );
		var skelName = new[] { stem, SetStem( named ) }.Where( s => s is not null ).Select( s => s + "_skeleton" ).FirstOrDefault( db.Ebx.ContainsKey );
		if ( skelName is null || db.GetPartition( skelName )?.Root is not { } skelRoot ) return default;
		var skeleton = Skeleton.FromEbx( skelName, skelRoot );
		if ( skeleton is null || skeleton.BoneCount <= maxUsedBone ) return default;

		try
		{
			var setName = named ?? stem + "_animationset";
			if ( db.GetPartition( setName )?.Root is not { } set ) return (skeleton, null);
			ulong rid = Convert.ToUInt64( set["AssetBankResource"] );
			var res = db.Res.Values.FirstOrDefault( r => r.ResRid == rid );
			if ( res is null ) return (skeleton, null);
			var bank = new Frostbite.Ant.AntBank( db.GetResData( res ) );
			var library = new Frostbite.Ant.AntLibrary( bank );
			var controller = bank.Objects.FirstOrDefault( o => o.Type == "ClipControllerData" );
			var anim = (controller?["Anim"] is Guid g ? bank.ByGuid.GetValueOrDefault( g ) : null)
				?? bank.Objects.FirstOrDefault( o => o.Type.EndsWith( "AnimationAsset", StringComparison.Ordinal ) );
			var clip = anim is null ? null : controller is null ? library.Decode( anim ) : library.Decode( anim, controller );
			return (skeleton, clip is { Channels.Count: > 0, FrameCount: > 0 } ? clip : null);
		}
		catch ( Exception e )
		{
			Log.Warning( $"no clip for {mesh}: {e.Message}" );
			return (skeleton, null);
		}
	}

	// Graphs that lay the section's own sheet out on its second UVs, the first tiling wear and detail: the sheet's goes first.
	DecodedSection SheetOnSecondUv( DecodedSection decoded, string[] graphs, int materialId )
	{
		if ( decoded.TexCoords1 is null || materialId < 0 || materialId >= graphs.Length
			|| !ShaderWords.Names( graphs[materialId], Conventions.ShaderWords.SheetOnSecondUv ) ) return decoded;
		// Second UVs left at one point (decals') hold no sheet.
		var first = decoded.TexCoords1[0];
		if ( decoded.TexCoords1.All( t => (t - first).LengthSquared < 1e-8f ) ) return decoded;
		return decoded.SwapUvs();
	}

	// Multiplies its colour map over what's below, instead of standing as an opaque white sheet.
	Material Shadow( Material material, string[] graphs, int materialId, BBox bounds )
	{
		if ( material is null || !ShadowShaders.Of( Conventions.ShaderWords, graphs, materialId ) || material.GetTexture( "g_tColor" ) is not { } color ) return material;
		var size = bounds.Size;
		if ( Math.Min( size.x, Math.Min( size.y, size.z ) ) > 0.02f * Math.Max( size.x, Math.Max( size.y, size.z ) ) ) return material;
		var shadow = FrostbiteMaterials.New( $"{material.Name}_shadow", FrostbiteMaterials.MultiplyShaderPath );
		shadow.Set( "g_tShadow", color );
		return shadow;
	}

	// An alpha-test section is cut out by its colour map's alpha, which then holds no smoothness.
	Material CutOut( Material material, string[] graphs, int materialId )
	{
		if ( material is null || !CutoutShaders.Of( Conventions.ShaderWords, graphs, materialId ) || material.GetTexture( "g_tColor" ) is null ) return material;
		material.Set( "g_flAlphaTest", 1f );
		material.Set( "g_flSmoothnessInAlpha", 0f );
		return material;
	}

	static string SetStem( string set )
	{
		if ( set is null ) return null;
		foreach ( var suffix in new[] { "_animationset", "_animset", "_anim" } )
			if ( set.EndsWith( suffix, StringComparison.OrdinalIgnoreCase ) ) return set[..^suffix.Length];
		return null;
	}

	// The piece's clip, frame by frame; bones it doesn't move keep their bind pose.
	static void AddPieceClip( ModelBuilder builder, Skeleton skeleton, Frostbite.Ant.AntClip clip )
	{
		var rig = new Frostbite.Ant.AntRig( skeleton );
		var anim = builder.AddAnimation( PieceClipName, clip.Fps ).WithLooping( false );
		for ( int f = 0; f < Math.Max( clip.FrameCount, 2 ); f++ )
		{
			var local = rig.BindLocal.ToArray();
			rig.ApplyLocal( clip, Math.Min( f, clip.FrameCount - 1 ), local );
			var model = rig.ToModel( local );
			var world = new Transform[model.Length];
			var frame = new List<Transform>( model.Length );
			for ( int b = 0; b < model.Length; b++ )
			{
				var t = model[b].ToTransform();
				world[b] = new Transform( ConvertPosition( t.Translation ), ConvertRotation( t ) );
				int p = skeleton.Parents[b];
				frame.Add( p >= 0 ? world[p].ToLocal( world[b] ) : world[b] );
			}
			anim.AddFrame( frame );
		}
	}

	// Bones are given in model space.
	static void AddBones( ModelBuilder builder, Skeleton skeleton )
	{
		for ( int i = 0; i < skeleton.BoneCount; i++ )
		{
			var pose = skeleton.ModelPose[i];
			int parent = skeleton.Parents[i];
			builder.AddBone( skeleton.BoneNames[i], ConvertPosition( pose.Translation ), ConvertRotation( pose ),
				parent >= 0 ? skeleton.BoneNames[parent] : null );
		}
	}

	// Bones past 255 can't be addressed by byte blend indices; move their weight to the nearest addressable ancestor.
	static int[] SkinBoneRemap( Skeleton skeleton )
	{
		var map = new int[skeleton.BoneCount];
		for ( int i = 0; i < map.Length; i++ )
		{
			int b = i;
			while ( b >= MaxSkinBones && skeleton.Parents[b] >= 0 ) b = skeleton.Parents[b];
			map[i] = b < MaxSkinBones ? b : 0;
		}
		return map;
	}

	// Whether none of a mesh's sections names a shader to draw it with.
	static bool OnlyCastsShadows( Frostbite.AssetDatabase db, string name, MeshSetLod lod, uint variation = 0 ) =>
		db.Conventions.SkipShaderlessMeshes && lod.Sections.Where( x => !string.IsNullOrEmpty( x.MaterialName ) )
			.All( x => db.Formats.Materials.Shaderless( db, name, x.MaterialId, variation ) );

	/// <summary>
	/// Whether a mesh that made no model isn't meant to: the game never draws it itself.
	/// </summary>
	internal static bool IsUndrawn( Frostbite.AssetDatabase db, string name )
	{
		try { return db.Res.TryGetValue( name, out var res ) && db.ReadMeshSet( res ).Lods is { Count: > 0 } lods && OnlyCastsShadows( db, name, lods[0] ); }
		catch { return false; }
	}

	// The mesh's own vertex colour (red in the low byte), white where it has none.
	static Color32 VertexColor( uint[] colors, int i )
	{
		if ( colors is null ) return Color32.White;
		uint c = colors[i];
		return new Color32( (byte)c, (byte)(c >> 8), (byte)(c >> 16), (byte)(c >> 24) );
	}
}
