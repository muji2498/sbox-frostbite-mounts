using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Levels;

/// <summary>
/// What the object blueprint beside a mesh says about its health: whether it has any, and the parts of a composite mesh that only its damaged states show.
/// </summary>
public static class DamageParts
{
	sealed record Info( bool HasHealth, int[] Damaged );

	static readonly Info None = new( false, Array.Empty<int>() );
	sealed class Known : System.Collections.Concurrent.ConcurrentDictionary<string, Info>;

	public static IReadOnlyCollection<int> Of( AssetDatabase db, string mesh ) => Read( db, mesh ).Damaged;

	/// <summary>
	/// Whether its object takes damage, or is one physics moves about.
	/// </summary>
	public static bool HasHealth( AssetDatabase db, string mesh ) => Read( db, mesh ).HasHealth;

	// A blueprint "{x}" draws the mesh "{x}_mesh"; each PartComponentData's first health state shows the part it starts as.
	static Info Read( AssetDatabase db, string mesh ) => db.Extension( _ => new Known() ).GetOrAdd( mesh, _ =>
	{
		if ( !mesh.EndsWith( "_mesh", StringComparison.OrdinalIgnoreCase ) ) return None;
		var blueprint = mesh[..^"_mesh".Length];
		if ( !db.Ebx.ContainsKey( blueprint ) ) return None;
		try
		{
			if ( db.GetPartition( blueprint )?.Root is not { Type: "ObjectBlueprint" } root || Deref( root["Object"] ) is not { } entity ) return None;
			var states = entity.GetArray( "Components" ).Select( Deref ).Where( c => c?.Type == "PartComponentData" )
				.Select( c => c.GetArray( "HealthStates" ).Select( Deref ).Where( s => s is not null ).Select( s => Part( s["PartIndex"] ) ).ToArray() )
				.Where( s => s.Length > 0 ).ToList();
			var first = states.Select( s => s[0] ).ToHashSet();
			var damaged = states.SelectMany( s => s.Skip( 1 ) ).Where( p => p >= 0 && !first.Contains( p ) ).Distinct().ToArray();
			return new Info( states.Count > 0 || entity.Type == "DynamicModelEntityData", damaged );
		}
		catch { return None; }
	} );

	static int Part( object value ) => value switch
	{
		int i => i,
		uint u => unchecked((int)u),
		_ => -1,
	};

	static EbxObject Deref( object value ) => value switch
	{
		EbxObject o => o,
		EbxPointer { Internal: { } i } => i,
		_ => null,
	};
}
