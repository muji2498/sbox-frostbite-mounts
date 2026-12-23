using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Levels;
using Frostbite.Resources;
static partial class Program
{
    /// <summary>levelmats {level} [filter] - for each distinct mesh's sections: the variation's texture parameters.</summary>
    static void RunLevelMats(AssetDatabase db, string level, string filter)
    {
        var lr = LevelReader.Read(db, level);
        var keys = new Dictionary<string, int>();
        foreach (var mesh in lr.Meshes.Select(m => m.Mesh).Distinct().OrderBy(m => m))
        {
            if (filter != null && !mesh.Contains(filter)) continue;
            if (!db.Res.TryGetValue(mesh, out var res)) continue;
            MeshSet ms; try { ms = db.ReadMeshSet(res); } catch { continue; }
            foreach (var s in ms.Lods[0].Sections)
            {
                var v = Frostbite.Fb2013.MeshVariationIndex.Of(db).Textures(mesh, s.MaterialId, "levels/", "");
                var key = string.Join(",", v.Keys.OrderBy(k => k));
                keys[key] = keys.GetValueOrDefault(key) + 1;
                if (filter != null) { Console.WriteLine($"{mesh} [{s.MaterialName}]"); foreach (var (k, t) in v) Console.WriteLine($"     {k,-28} {t}"); }
            }
        }
        foreach (var kv in keys.OrderByDescending(k => k.Value).Take(60)) Console.WriteLine($"{kv.Value,5} {kv.Key}");
    }
}
