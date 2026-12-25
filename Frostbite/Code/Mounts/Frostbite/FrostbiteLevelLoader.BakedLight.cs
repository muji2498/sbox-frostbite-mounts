using System.Linq;
using Frostbite.Levels;

namespace FrostbiteMounts;

sealed partial class FrostbiteLevelLoader
{
	// The lightmaps the game baked for the level, and the rooms that reflect themselves; null where its meshes have no lightmap.
	FrostbiteLightmaps.Level AddBakedLight( GameObject root, LevelReader level )
	{
		var rooms = level.ReadReflections();
		var lightmaps = FrostbiteLightmaps.Register( LevelKey, Host.Ident, level );
		if ( lightmaps is null && rooms.Count == 0 ) return null;

		float luminance = level.Environment?.LuminanceToScene ?? 1;
		var light = root.Components.Create<FrostbiteLightmaps>();
		light.Key = LevelKey;
		light.Luminance = luminance;

		if ( rooms.Count == 0 ) return lightmaps;
		var parent = new GameObject( root, true, "Reflections" );
		// Of rooms in one another the smallest counts.
		foreach ( var (room, box) in rooms.Select( r => (r, Box: ToTransform( r.Box )) ).OrderByDescending( r => r.Box.Scale.x * r.Box.Scale.y * r.Box.Scale.z ) )
		{
			if ( Host.LoadTexture( room.Cubemap ) is not { IsCube: true } picture ) continue;
			var go = new GameObject( parent, true, FileName( room.Cubemap ) );
			go.WorldPosition = box.Position;
			go.WorldRotation = box.Rotation;
			var probe = go.Components.Create<EnvmapProbe>( false );
			probe.Mode = EnvmapProbe.EnvmapProbeMode.CustomTexture;
			probe.Texture = picture;
			probe.Projection = SceneCubemap.ProjectionMode.Box;
			probe.Bounds = BBox.FromPositionAndSize( Vector3.Zero, box.Scale * FrostbiteModelLoader.Scale );
			probe.Feathering = room.Fade * FrostbiteModelLoader.Scale;
			float strength = room.Scale * luminance;
			probe.TintColor = new Color( strength, strength, strength );
			probe.Priority = ++light.Rooms;
			probe.Enabled = true;
		}
		return lightmaps;
	}
}
