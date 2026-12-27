using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace FrostbiteMounts;

sealed record GlassPane( Model Model, Material Material, Vector3 Normal, FrostbiteModelLoader.ModelVertex[] Triangles );

public sealed class FrostbiteWindows : Component
{
	[Property] public string Mount { get; set; }
	[Property] public string Mesh { get; set; }

	/// <summary>
	/// Starts every pane's key, followed by ".{pane}".
	/// </summary>
	[Property] public string Key { get; set; }

	[Property] public bool Moves { get; set; }

	protected override void OnAwake() => Build();

	// Adds its panes as children; none if its mesh's model hasn't been read this session.
	internal void Build()
	{
		if ( Mesh is null || Components.GetAll<FrostbiteGlass>( FindMode.EverythingInDescendants ).Any() ) return;
		if ( !FrostbiteGlass.Panes.TryGetValue( (Mount, Mesh), out var panes ) )
		{
			// The model's read once per session: reading it takes its panes out.
			Model.Load( $"mount://{Mount}/{Mesh}.vmdl" );
			if ( !FrostbiteGlass.Panes.TryGetValue( (Mount, Mesh), out panes ) ) return;
		}
		for ( int p = 0; p < panes.Length; p++ )
		{
			var pane = new GameObject( GameObject, true, "Glass" ) { Flags = GameObjectFlags.NotSaved };
			pane.Tags.Add( "glass" ); // seen through by FrostbiteWater
			pane.AddComponent<ModelRenderer>().Model = panes[p].Model;
			pane.AddComponent<ModelCollider>().Static = !Moves;
			var glass = pane.AddComponent<FrostbiteGlass>();
			glass.Key = $"{Key}.{p}";
			glass.Mount = Mount;
			glass.Mesh = Mesh;
			glass.Index = p;
		}
	}
}

/// <summary>
/// A pane of window glass that shatters when shot.
/// </summary>
public sealed class FrostbiteGlass : Component, Component.IDamageable
{
	internal static readonly ConcurrentDictionary<(string Mount, string Mesh), GlassPane[]> Panes = new();

	/// <summary>Drops a mount's panes. Its models list them again as they're read.</summary>
	internal static void Release( string mount )
	{
		foreach ( var key in Panes.Keys.Where( k => k.Mount == mount ) ) Panes.TryRemove( key, out _ );
	}

	// The widest a pane is, in inches. Wider glass is part of a building's curtain wall.
	internal const float Largest = 420f;

	// The narrowest a pane is, in inches, across either way: smaller pieces are debris or trim.
	internal const float Smallest = 10f;

	// The most panes a mesh's glass is split into: each is a renderer and collider of its own.
	internal const int MostPanes = 16;

	internal const int MostShards = 40;

	// A shard's longest edge it's split below, in inches.
	const float ShardSize = 14f;

	// How long shards lie about, in seconds.
	const float ShardLife = 6f;

	/// <summary>
	/// Names it the same on every player's machine.
	/// </summary>
	[Property] public string Key { get; set; }

	[Property] public float Health { get; set; } = 1;

	/// <summary>
	/// Which pane it is. The level is saved as a scene, so the pane is found again from these.
	/// </summary>
	[Property] public string Mount { get; set; }
	[Property] public string Mesh { get; set; }
	[Property] public int Index { get; set; } = -1;

	// Its pane; null if its mesh hasn't loaded this session, and it then breaks without shards.
	internal GlassPane Pane => Mesh is not null && Panes.TryGetValue( (Mount, Mesh), out var panes ) && Index >= 0 && Index < panes.Length ? panes[Index] : null;

	float _damage;
	bool _broken;
	bool _off;

	public bool Broken => _broken;

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( _broken || Key is null ) return;
		var direction = damage.Origin != damage.Position ? (damage.Position - damage.Origin).Normal : -damage.Normal;
		RequestDamage( Key, damage.Damage, damage.Position, direction );
	}

	static FrostbiteGlass Find( string key ) => Game.ActiveScene?.GetAllComponents<FrostbiteGlass>().FirstOrDefault( g => g.Key == key );

	[Rpc.Host]
	static void RequestDamage( string key, float amount, Vector3 at, Vector3 direction )
	{
		if ( Find( key ) is not { _broken: false } pane ) return;
		pane._damage += amount;
		if ( pane._damage >= pane.Health ) BroadcastBreak( key, at, direction );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void BroadcastBreak( string key, Vector3 at, Vector3 direction ) => FrostbiteStreaming.Tell( () => Find( key ), pane => pane.Break( at, direction ) );

	internal void Restore()
	{
		_broken = false;
		_damage = 0;
		Show( true );
	}

	// Shows its mesh or not; a broken pane stays broken.
	internal void Switch( bool on )
	{
		_off = !on;
		Show( !_broken );
	}

	void Show( bool shown )
	{
		shown &= !_off;
		foreach ( var r in Components.GetAll<ModelRenderer>( FindMode.EverythingInSelf ) ) r.Enabled = shown;
		foreach ( var c in Components.GetAll<Collider>( FindMode.EverythingInSelf ) ) c.Enabled = shown;
	}

	internal void Break( Vector3 at, Vector3 direction, int shards = MostShards )
	{
		if ( _broken ) return;
		_broken = true;
		Show( false );

		Sound.Play( "sounds/impacts/bullets/impact-bullet-glass.sound", at );
		try { GameObject.Clone( "prefabs/surface/glass_bullet.prefab", new Transform( at, Rotation.LookAt( -direction ) ) ); }
		catch ( Exception e ) { Log.Trace( $"Frostbite: no glass impact effect: {e.Message}" ); }

		if ( Pane is { } pane ) Shatter( pane, at, direction, shards );
	}

	void Shatter( GlassPane pane, Vector3 at, Vector3 direction, int shards )
	{
		var world = WorldTransform;
		var normal = world.Rotation * pane.Normal;
		foreach ( var (a, b, c) in Split( pane.Triangles, shards ) )
		{
			var centre = (a.Position + b.Position + c.Position) / 3;
			var model = ShardModel( pane, a, b, c, centre );
			if ( model is null ) continue;

			var go = new GameObject( true, "Glass Shard" );
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			go.WorldTransform = new Transform( world.PointToWorld( centre ), world.Rotation, world.Scale );
			go.AddComponent<ModelRenderer>().Model = model;
			var collider = go.AddComponent<ModelCollider>();
			collider.Model = model;
			collider.Surface = Surface.FindByName( "glass" );
			var body = go.AddComponent<Rigidbody>();

			float near = MathF.Max( 0, 1 - go.WorldPosition.Distance( at ) / 120f );
			var push = Vector3.Dot( direction, normal ) >= 0 ? normal : -normal;
			body.Velocity = push * (20 + 180 * near) + direction * 60 * near + Vector3.Random * 25;
			body.AngularVelocity = Vector3.Random * 8;
			go.AddComponent<FrostbiteShard>().Life = ShardLife * Random.Shared.Float( 0.7f, 1.3f );
		}
	}

	IEnumerable<(FrostbiteModelLoader.ModelVertex, FrostbiteModelLoader.ModelVertex, FrostbiteModelLoader.ModelVertex)> Split( FrostbiteModelLoader.ModelVertex[] triangles, int most )
	{
		var pieces = new List<(FrostbiteModelLoader.ModelVertex A, FrostbiteModelLoader.ModelVertex B, FrostbiteModelLoader.ModelVertex C)>();
		for ( int i = 0; i + 2 < triangles.Length; i += 3 ) pieces.Add( (triangles[i], triangles[i + 1], triangles[i + 2]) );
		if ( pieces.Count > most ) return pieces.OrderByDescending( p => Longest( p.A, p.B, p.C ).Length ).Take( most ).Select( p => (p.A, p.B, p.C) );

		while ( pieces.Count < most )
		{
			int biggest = 0;
			float longest = 0;
			for ( int i = 0; i < pieces.Count; i++ )
			{
				float l = Longest( pieces[i].A, pieces[i].B, pieces[i].C ).Length;
				if ( l > longest ) { longest = l; biggest = i; }
			}
			if ( longest < ShardSize ) break;

			// Split near the middle, so the pieces aren't all alike.
			var (a, b, c) = pieces[biggest];
			var (edge, _) = Longest( a, b, c );
			if ( edge == 1 ) (a, b, c) = (b, c, a);
			else if ( edge == 2 ) (a, b, c) = (c, a, b);
			var m = Lerp( a, b, Random.Shared.Float( 0.35f, 0.65f ) );
			pieces[biggest] = (a, m, c);
			pieces.Add( (m, b, c) );
		}
		return pieces.Select( p => (p.A, p.B, p.C) );
	}

	// Which edge of a triangle is longest (0: a-b, 1: b-c, 2: c-a), and its length.
	static (int Edge, float Length) Longest( in FrostbiteModelLoader.ModelVertex a, in FrostbiteModelLoader.ModelVertex b, in FrostbiteModelLoader.ModelVertex c )
	{
		float ab = a.Position.Distance( b.Position ), bc = b.Position.Distance( c.Position ), ca = c.Position.Distance( a.Position );
		return ab >= bc && ab >= ca ? (0, ab) : bc >= ca ? (1, bc) : (2, ca);
	}

	static FrostbiteModelLoader.ModelVertex Lerp( in FrostbiteModelLoader.ModelVertex a, in FrostbiteModelLoader.ModelVertex b, float t ) => a with
	{
		Position = Vector3.Lerp( a.Position, b.Position, t, false ),
		TexCoord = Vector2.Lerp( a.TexCoord, b.TexCoord, t, false ),
		TexCoord2 = Vector2.Lerp( a.TexCoord2, b.TexCoord2, t, false ),
	};

	static Model ShardModel( GlassPane pane, FrostbiteModelLoader.ModelVertex a, FrostbiteModelLoader.ModelVertex b, FrostbiteModelLoader.ModelVertex c, Vector3 centre )
	{
		var normal = pane.Normal;
		var front = new[] { a, b, c };
		var vertices = new FrostbiteModelLoader.ModelVertex[6];
		for ( int i = 0; i < 3; i++ )
		{
			vertices[i] = front[i] with { Position = front[i].Position - centre, Normal = normal };
			vertices[i + 3] = vertices[i] with { Normal = -normal };
		}
		var indices = new[] { 0, 1, 2, 5, 4, 3 };

		var mesh = new Sandbox.Mesh( pane.Material ) { Bounds = BBox.FromPoints( vertices.Select( v => v.Position ) ) };
		mesh.CreateVertexBuffer( vertices.Length, vertices.AsSpan() );
		mesh.CreateIndexBuffer( indices.Length, indices.AsSpan() );

		var hull = vertices.Take( 3 ).SelectMany( v => new[] { v.Position + normal * 0.4f, v.Position - normal * 0.4f } ).ToList();
		return FrostbiteMaterials.Anchor( Model.Builder.AddMesh( mesh ).AddCollisionHull( hull ).WithMass( 2 ).Create(), pane.Material );
	}

	// Corners are matched by place, not index: a pane's faces and edges are often separate vertices.
	internal static List<List<int>> Pieces( FrostbiteModelLoader.ModelVertex[] vertices, int[] indices )
	{
		var welded = new int[vertices.Length];
		var places = new Dictionary<(int, int, int), int>();
		for ( int v = 0; v < vertices.Length; v++ )
		{
			var p = vertices[v].Position * 10;
			var key = ((int)MathF.Round( p.x ), (int)MathF.Round( p.y ), (int)MathF.Round( p.z ));
			if ( !places.TryGetValue( key, out welded[v] ) ) places[key] = welded[v] = places.Count;
		}

		var parent = Enumerable.Range( 0, places.Count ).ToArray();
		int Root( int i )
		{
			while ( parent[i] != i ) i = parent[i] = parent[parent[i]];
			return i;
		}
		for ( int t = 0; t + 2 < indices.Length; t += 3 )
		{
			int a = Root( welded[indices[t]] );
			parent[Root( welded[indices[t + 1]] )] = a;
			parent[Root( welded[indices[t + 2]] )] = a;
		}

		var pieces = new Dictionary<int, List<int>>();
		for ( int t = 0; t + 2 < indices.Length; t += 3 )
		{
			int root = Root( welded[indices[t]] );
			if ( !pieces.TryGetValue( root, out var piece ) ) pieces[root] = piece = new List<int>();
			piece.Add( t / 3 );
		}
		return pieces.Values.ToList();
	}

	internal static GlassPane Build( string name, Material material, FrostbiteModelLoader.ModelVertex[] vertices, int[] indices, List<int> triangles )
	{
		// Turned the way of the first: a pane drawn from both sides has each face's triangles facing away from the other's.
		Vector3 Facing( int t ) => Vector3.Cross( vertices[indices[t * 3 + 1]].Position - vertices[indices[t * 3]].Position, vertices[indices[t * 3 + 2]].Position - vertices[indices[t * 3]].Position );
		var first = Facing( triangles[0] );
		var sum = Vector3.Zero;
		foreach ( var t in triangles ) { var f = Facing( t ); sum += Vector3.Dot( f, first ) >= 0 ? f : -f; }
		if ( sum.LengthSquared < 1e-6f ) return null;
		var normal = sum.Normal;

		var remap = new Dictionary<int, int>();
		var paneVertices = new List<FrostbiteModelLoader.ModelVertex>();
		var paneIndices = new List<int>();
		var front = new List<FrostbiteModelLoader.ModelVertex>();
		foreach ( var t in triangles )
		{
			for ( int k = 0; k < 3; k++ )
			{
				int v = indices[t * 3 + k];
				if ( !remap.TryGetValue( v, out int at ) ) { remap[v] = at = paneVertices.Count; paneVertices.Add( vertices[v] ); }
				paneIndices.Add( at );
			}
			if ( Vector3.Dot( Facing( t ), normal ) > 0 )
				front.AddRange( new[] { vertices[indices[t * 3]], vertices[indices[t * 3 + 1]], vertices[indices[t * 3 + 2]] } );
		}

		var points = paneVertices.Select( v => v.Position ).ToList();
		var bounds = BBox.FromPoints( points );
		var mesh = new Sandbox.Mesh( material ) { Bounds = bounds };
		mesh.CreateVertexBuffer( paneVertices.Count, paneVertices.ToArray().AsSpan() );
		mesh.CreateIndexBuffer( paneIndices.Count, paneIndices.ToArray().AsSpan() );
		var hull = points.SelectMany( p => new[] { p + normal * 0.5f, p - normal * 0.5f } ).ToList();
		var model = FrostbiteMaterials.Anchor( Model.Builder.WithName( name ).AddMesh( mesh ).AddTraceMesh( points, paneIndices ).AddCollisionHull( hull ).Create(), material );
		return new GlassPane( model, material, normal, front.ToArray() );
	}
}

public sealed class FrostbiteShard : Component
{
	public float Life { get; set; } = 6;

	TimeSince _born;

	protected override void OnStart() => _born = 0;

	protected override void OnUpdate()
	{
		if ( _born > Life ) GameObject.Destroy();
	}
}
