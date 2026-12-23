using System;
using System.Collections.Concurrent;
using Frostbite.Ebx;

namespace Frostbite.Resources;

/// <summary>
/// How a mesh sways in the wind (its asset's ProceduralAnimationTypeWiggle): foliage, washing on a line, hanging
/// cables. Its vertex colours say how much each vertex moves (red) and its phase (green).
/// </summary>
/// <param name="Bend">How far the whole mesh bends over.</param>
/// <param name="Speed">How fast it sways.</param>
/// <param name="Wind">How much the level's wind moves it.</param>
/// <param name="Method">The game's way of swaying it: 1 a tree, 2 a bush.</param>
public readonly record struct MeshWiggle( float Bend, float Speed, float Wind, int Method )
{
	sealed class Known : ConcurrentDictionary<string, MeshWiggle?>;

	// The sway a mesh names; null when it doesn't sway.
	public static MeshWiggle? Of( AssetDatabase db, string mesh ) => db is null || mesh is null ? null : db.Extension( _ => new Known() ).GetOrAdd( mesh, _ =>
	{
		var asset = db.Ebx.ContainsKey( mesh ) ? db.GetPartition( mesh )?.Root : null;
		var wiggle = asset?["ProceduralAnimation"] switch
		{
			EbxObject o => o,
			EbxPointer { Internal: { } i } => i,
			_ => null,
		};
		if ( wiggle?.Type != "ProceduralAnimationTypeWiggle" ) return null;
		static float Finite( float x ) => float.IsFinite( x ) ? Math.Max( x, 0 ) : 0;
		return new MeshWiggle( Finite( wiggle.Get( "BendMultiplier", 0f ) ), Finite( wiggle.Get( "WiggleSpeedMultiplier", 1f ) ),
			Finite( wiggle.Get( "WindInfluenceMultiplier", 1f ) ), wiggle["WiggleMethod"] is IConvertible m ? Convert.ToInt32( m ) : 0 );
	} );
}
