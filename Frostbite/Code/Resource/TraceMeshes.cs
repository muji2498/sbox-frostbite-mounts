using System;

namespace FrostbiteMounts;

/// <summary>
/// What an editor's click lands on. The engine traces a model made in code by the trace mesh it's given, not by what it draws:
/// without one, clicks in the scene view go through it.
/// </summary>
static class TraceMeshes
{
	/// <summary>Lets traces against render meshes hit a drawn mesh.</summary>
	public static void AddTraceMesh( this ModelBuilder builder, FrostbiteModelLoader.ModelVertex[] vertices, int[] indices )
	{
		var points = new Vector3[vertices.Length];
		for ( int i = 0; i < points.Length; i++ ) points[i] = vertices[i].Position;
		builder.AddTraceMesh( points.AsSpan(), indices.AsSpan() );
	}
}
