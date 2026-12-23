using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>shaderless {level} - the level's meshes with sections whose material names no shader, and how many places each.</summary>
    static void RunShaderless(AssetDatabase db, string levelName)
    {
        var level = Frostbite.Levels.LevelReader.Read(db, levelName);
        int meshes = 0;
        foreach (var g in level.Meshes.GroupBy(m => m.Mesh).OrderByDescending(g => g.Count()))
        {
            var set = db.Ebx.ContainsKey(g.Key) && db.GetPartition(g.Key).Root?["MeshSetResource"] is ulong rid && db.ResByRid.TryGetValue(rid, out var res) ? db.ReadMeshSet(res) : null;
            if (set is null || set.Lods.Count == 0) continue;
            var lod = set.Lods[0];
            var none = lod.Sections.Where(s => !string.IsNullOrEmpty(s.MaterialName) && s.PrimitiveCount > 0 && db.Formats.Materials.Shaderless(db, g.Key, s.MaterialId)).ToList();
            if (none.Count == 0) continue;
            meshes++;
            Console.WriteLine($"{g.Count(),5}x {g.Key}: {none.Count} of {lod.Sections.Count(s => !string.IsNullOrEmpty(s.MaterialName))} sections ({string.Join(", ", none.Select(s => s.MaterialName).Distinct())})");
        }
        Console.WriteLine($"{meshes} meshes with shaderless sections");
    }
}
