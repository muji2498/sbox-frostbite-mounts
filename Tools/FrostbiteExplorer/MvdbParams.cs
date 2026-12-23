using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
using Frostbite.Levels;
static partial class Program
{
    /// <summary>levelparams {level} - parameter sets of the level's mesh materials that have no Diffuse, with examples.</summary>
    static void RunLevelParams(AssetDatabase db, string level)
    {
        var meshes = LevelReader.Read(db, level).Meshes.Select(m => m.Mesh).Distinct().ToList();
        var sets = new Dictionary<string, List<string>>();
        int withDiffuse = 0, none = 0;
        foreach (var mesh in meshes)
        {
            var ms = db.ReadMeshSet(db.Res[mesh]);
            foreach (var sec in ms.Lods[0].Sections.Where(s => !string.IsNullOrEmpty(s.MaterialName)))
            {
                var t = Frostbite.Fb2013.MeshVariationIndex.Of(db).Textures(mesh, sec.MaterialId, "levels/", "");
                if (t.ContainsKey("Diffuse")) { withDiffuse++; continue; }
                if (t.Count == 0) { none++; if (none % 25 == 1) Console.WriteLine($"  none: {mesh} [{sec.MaterialName}] mat {sec.MaterialId}"); continue; }
                var key = string.Join(",", t.Keys.OrderBy(k => k));
                if (!sets.TryGetValue(key, out var l)) sets[key] = l = new();
                l.Add($"{mesh} [{sec.MaterialName}] " + string.Join(" ", t.Select(kv => $"{kv.Key}={kv.Value.Split('/').Last()}")));
            }
        }
        Console.WriteLine($"sections with Diffuse {withDiffuse}, no params {none}");
        foreach (var kv in sets.OrderByDescending(k => k.Value.Count).Take(15)) { Console.WriteLine($"{kv.Value.Count,4} {kv.Key}"); foreach (var e in kv.Value.Take(2)) Console.WriteLine("       " + e); }
    }
}
