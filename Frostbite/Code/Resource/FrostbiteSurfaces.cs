using System.Collections.Generic;
using System.Linq;
using Frostbite;

namespace FrostbiteMounts;

/// <summary>
/// The engine's surfaces for what a model's collision is made of, by the numbers the game has for its materials. Each is added to the
/// model the first time it's asked for.
/// </summary>
sealed class FrostbiteSurfaces( ModelBuilder builder, GameConventions conventions )
{
	const string Default = "default";

	readonly Dictionary<string, byte> _added = new();

	/// <summary>The name of the engine's surface for a material.</summary>
	public static string NameOf( GameConventions conventions, int material ) =>
		conventions.MaterialSurfaces is { } surfaces && surfaces.TryGetValue( material, out var name ) ? name : Default;

	/// <summary>A material's surface, by its place among the model's.</summary>
	public byte Of( int material )
	{
		var name = NameOf( conventions, material );
		if ( _added.TryGetValue( name, out var place ) ) return place;
		builder.AddSurface( Surface.FindByName( name ) );
		return _added[name] = (byte)_added.Count;
	}

	/// <summary>The surfaces of a collision mesh's triangles, given their materials.</summary>
	public List<byte> Of( IEnumerable<byte> materials ) => materials.Select( m => Of( m ) ).ToList();
}
