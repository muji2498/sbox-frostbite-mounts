using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Frostbite;
using Frostbite.Levels;

static partial class Program
{
    /// <summary>lightmaps [level...] - the light baked for each level listed, or for every level: how many of its lightmaps' places
    /// its meshes find, and which rooms reflect a picture of themselves.</summary>
    static void RunLightmaps(AssetDatabase db, string[] levels)
    {
        bool all = levels.Length == 0;
        foreach (var name in all ? LevelReader.FindLevels(db).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray() : levels)
        {
            try
            {
                var level = LevelReader.Read(db, name);
                var lightmaps = level.ReadLightmaps();
                var rooms = level.ReadReflections();
                if (all && level.BakedLights.Count == 0) continue;
                Console.WriteLine($"{name}: {level.BakedLights.Count} baked lights, {rooms.Count} rooms reflect");
                foreach (var lightmap in lightmaps)
                {
                    var found = level.Meshes.Select(m => lightmap.PlaceOf(m.Mesh, m.Transform)).Where(p => p is not null).ToList();
                    var texture = db.ReadTexture(db.Res[lightmap.Brightness]);
                    Console.WriteLine($"  {Path.GetFileName(lightmap.Brightness)} {texture.Width}x{texture.Height}: {found.Count} of {level.Meshes.Count} meshes, in {found.Distinct().Count()} of its {lightmap.Count} places");
                }
                if (all) continue;
                foreach (var room in rooms)
                {
                    var at = room.Box.Transform(Vector3.Zero);
                    Console.WriteLine($"  room at {at.x:0} {at.y:0} {at.z:0}: {Path.GetFileName(room.Cubemap)}, {db.ReadTexture(db.Res[room.Cubemap]).Width} wide, x{room.Scale:0.##}");
                }
            }
            catch (Exception x) { Console.WriteLine($"{name}: FAILED {x.Message}"); }
        }
    }
}
