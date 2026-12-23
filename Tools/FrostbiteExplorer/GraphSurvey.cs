using System;
using System.Linq;
using Frostbite;
using Frostbite.Levels;
using Frostbite.Resources;

static partial class Program
{
    /// <summary>graphs {level} [filter] - the shader graphs a level's mesh sections use, with how many sections and a few material names.</summary>
    static void RunGraphs(AssetDatabase db, string level, string filter)
    {
        var lr = LevelReader.Read(db, level);
        var graphs = new System.Collections.Generic.Dictionary<string, (int Count, System.Collections.Generic.HashSet<string> Names)>();
        foreach (var mesh in lr.Meshes.Select(m => m.Mesh).Distinct())
        {
            if (!db.Res.TryGetValue(mesh, out var res)) continue;
            MeshSet ms; try { ms = db.ReadMeshSet(res); } catch { continue; }
            foreach (var s in ms.Lods[0].Sections.Where(s => !string.IsNullOrEmpty(s.MaterialName)).DistinctBy(s => s.MaterialId))
            {
                var g = GraphOf(db, mesh, s.MaterialId);
                g = g[..(g.IndexOf(" texparams") is var i && i >= 0 ? i : g.Length)];
                if (!graphs.TryGetValue(g, out var e)) e = (0, new());
                if (e.Names.Count < 4) e.Names.Add($"{System.IO.Path.GetFileName(mesh)}[{s.MaterialName}]");
                graphs[g] = (e.Count + 1, e.Names);
            }
        }
        foreach (var (g, e) in graphs.OrderByDescending(x => x.Value.Count))
            if (filter == null || g.Contains(filter, StringComparison.OrdinalIgnoreCase) || e.Names.Any(n => n.Contains(filter, StringComparison.OrdinalIgnoreCase)))
                Console.WriteLine($"{e.Count,5} {g}  {string.Join(" ", e.Names)}");
    }
}
