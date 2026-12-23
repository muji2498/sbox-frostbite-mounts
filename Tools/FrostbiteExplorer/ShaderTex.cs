using System;
using System.Linq;
using Frostbite;
using Frostbite.Levels;
using Frostbite.Resources;
static partial class Program
{
    static string GraphOf(AssetDatabase db, string mesh, int id)
    {
        var m = db.GetPartition(mesh)?.Root?.GetArray("Materials");
        var mat = m != null && id < m.Count ? (m[id] as Frostbite.Ebx.EbxObject ?? (m[id] as Frostbite.Ebx.EbxPointer)?.Internal) : null;
        var sh = mat?["Shader"] as Frostbite.Ebx.EbxObject;
        var tp = sh?.GetArray("TextureParameters")?.Count;
        return sh?["Shader"] is Frostbite.Ebx.EbxPointer { External: { } e } ? db.ResolveFileGuid(e.FileGuid, "") + $" texparams {tp}" : "none";
    }
    /// <summary>shadertex {level} [mesh filter] - the shader database's textures for a level's meshes (and how many have none).</summary>
    static void RunShaderTex(AssetDatabase db, string level, string filter)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Frostbite.Fb2013.LevelShaderDatabases.Of(db).Load(level + "/shaderdb");
        Console.WriteLine($"loaded in {sw.ElapsedMilliseconds} ms");
        var lr = LevelReader.Read(db, level);
        int sections = 0, found = 0, neither = 0; var missing = new System.Collections.Generic.List<string>();
        foreach (var mesh in lr.Meshes.Select(m => m.Mesh).Distinct().OrderBy(m => m))
        {
            if (!db.Res.TryGetValue(mesh, out var res)) continue;
            MeshSet ms; try { ms = db.ReadMeshSet(res); } catch { continue; }
            foreach (var s in ms.Lods[0].Sections.DistinctBy(s => s.MaterialId))
            {
                var t = Frostbite.Fb2013.LevelShaderDatabases.Of(db).GraphTextures(mesh, s.MaterialId);
                sections++; if (t.Count > 0) found++;
                else if (Frostbite.Fb2013.MeshVariationIndex.Of(db).Textures(mesh, s.MaterialId, "levels/", "").Count == 0) { neither++; if (missing.Count < 40) missing.Add($"{mesh} [{s.MaterialName}] graph {GraphOf(db, mesh, s.MaterialId)}"); }
                if (filter != null && mesh.Contains(filter)) Console.WriteLine($"{mesh} [{s.MaterialName}] {string.Join(", ", t)}");
            }
        }
        Console.WriteLine($"{found}/{sections} materials have shader textures, {neither} have neither those nor a variation");
        foreach (var m in missing) Console.WriteLine("  " + m);
    }
}
