using System;
using System.Linq;
using System.Collections.Generic;
using Frostbite;
static partial class Program
{
    /// <summary>primtypes {level} - the level's placed meshes by their first LOD's primitive types, and those with no triangle list.</summary>
    static void RunPrimTypes(AssetDatabase db, string level)
    {
        var lr = Frostbite.Levels.LevelReader.Read(db, level);
        var counts = new Dictionary<string, int>();
        var patchOnly = new List<string>();
        foreach (var mesh in lr.Meshes.Select(m => m.Mesh).Distinct())
        {
            if (!db.Res.TryGetValue(mesh, out var res)) continue;
            var ms = db.ReadMeshSet(res);
            if (ms.Lods.Count == 0) continue;
            var types = ms.Lods[0].Sections.Where(s => !string.IsNullOrEmpty(s.MaterialName) && s.PrimitiveCount > 0).Select(s => s.PrimitiveType).Distinct().OrderBy(t => t).ToList();
            var key = string.Join("+", types);
            counts[key] = (counts.TryGetValue(key, out var c) ? c : 0) + 1;
            if (types.Count > 0 && !types.Contains((byte)3)) patchOnly.Add(mesh);
        }
        foreach (var kv in counts.OrderByDescending(k => k.Value)) Console.WriteLine($"{kv.Value,6} meshes with types {kv.Key}");
        Console.WriteLine($"{patchOnly.Count} meshes with no triangle list:");
        foreach (var m in patchOnly.Take(40)) Console.WriteLine("  " + m);
    }
}
