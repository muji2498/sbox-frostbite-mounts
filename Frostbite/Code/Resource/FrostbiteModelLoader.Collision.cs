using System;
using Frostbite.Levels;
using Frostbite.Resources;

namespace FrostbiteMounts;

partial class FrostbiteModelLoader
{
	// How far past a pane of glass its collision can lie, in inches.
	const float PaneMargin = 2;

	// How far past an object what shots hit can lie and still be what it's made of, in its own size.
	const float ShotMargin = 0.25f;

	/// <summary>
	/// Gives the model the shapes the game has for its object: what shots hit, which follows its surface, or the simpler ones that things
	/// bump into, which are solid and so can move. False where the game has none for the parts it's of.
	/// </summary>
	bool AddGameCollision( Frostbite.AssetDatabase db, ModelBuilder builder, BBox bounds, bool surface, bool sways, List<GlassPane> panes )
	{
		if ( db.Formats.Collision?.Read( db, AssetName ) is not { } collision ) return false;
		bool shots = surface;
		var shapes = Shapes();
		if ( shapes.Count == 0 )
		{
			shots = !shots;
			shapes = Shapes();
		}
		if ( shapes.Count == 0 ) return false;
		var taken = panes.Select( p => p.Model.Bounds.Grow( PaneMargin ) ).ToArray();

		var surfaces = new FrostbiteSurfaces( builder, Conventions );
		var points = new List<Vector3>();
		var indices = new List<int>();
		var materials = new List<byte>();
		// How much of its solid shapes each surface is: a model has one for all of them.
		var solids = new Dictionary<string, float>();

		foreach ( var shape in shapes )
		{
			var at = shape.Points.Select( ConvertPosition ).ToArray();
			if ( surface && shape.Form == CollisionForm.Mesh )
			{
				int first = points.Count, count = materials.Count;
				for ( int t = 0; t < shape.Materials.Length; t++ )
				{
					int a = shape.Indices[t * 3], b = shape.Indices[t * 3 + 1], c = shape.Indices[t * 3 + 2];
					int material = MaterialGrid.MaterialOf( shape.Materials[t] );
					if ( IsLeftOut( material, BBox.FromPoints( new[] { at[a], at[b], at[c] } ) ) ) continue;
					indices.Add( first + a );
					indices.Add( first + b );
					indices.Add( first + c );
					materials.Add( surfaces.Of( material ) );
				}
				if ( materials.Count > count ) points.AddRange( at );
				continue;
			}

			var box = BBox.FromPoints( at );
			int solid = MaterialGrid.MaterialOf( shape.Materials[0] );
			if ( IsLeftOut( solid, box ) ) continue;
			if ( shape.Form == CollisionForm.Capsule )
			{
				float radius = shape.Radius * Scale;
				if ( at.Length == 1 ) builder.AddCollisionSphere( radius, at[0] );
				else builder.AddCollisionCapsule( at[0], at[1], radius );
			}
			else if ( at.Length >= 4 ) builder.AddCollisionHull( at.ToList() );
			else continue;
			var name = FrostbiteSurfaces.NameOf( Conventions, solid );
			solids[name] = solids.GetValueOrDefault( name ) + MathF.Max( box.Volume, 1 );
		}

		if ( indices.Count > 0 ) builder.AddCollisionMesh( points, indices, materials );
		if ( solids.Count > 0 ) builder.WithSurface( solids.MaxBy( s => s.Value ).Key );
		return true;

		List<CollisionShape> Shapes()
		{
			var found = collision.For( shots ? CollisionRole.Raycast : CollisionRole.Collision ).Where( s => _parts is null || _parts( s.Part ) ).ToList();
			if ( !shots ) return found;
			found.RemoveAll( s => s.Materials.All( m => IsLeaves( MaterialGrid.MaterialOf( m ) ) ) );
			if ( found.Count == 0 ) return found;
			// Shots can count from well away from their object: a bird flies off when one passes by.
			var size = bounds.Size;
			var around = bounds.Grow( MathF.Max( size.x, MathF.Max( size.y, size.z ) ) * ShotMargin );
			return around.Contains( BBox.FromPoints( found.SelectMany( s => s.Points ).Select( ConvertPosition ) ) ) ? found : new();
		}

		bool IsLeaves( int material ) => Conventions.LeafMaterials.Contains( material );

		// Leaves, but for a hedge that's there to bump into, and panes, which collide on their own until they break. Glass can span
		// several of them, and what has no material is glass if it lies in one.
		bool IsLeftOut( int material, BBox box ) => IsLeaves( material ) ? shots || sways
			: material == 0 ? taken.Any( p => p.Contains( box ) )
			: taken.Length > 0 && FrostbiteSurfaces.NameOf( Conventions, material ) == "glass" && taken.Any( p => p.Overlaps( box ) );
	}
}
