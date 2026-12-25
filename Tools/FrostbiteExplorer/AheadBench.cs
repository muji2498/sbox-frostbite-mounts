using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Frostbite;
using Frostbite.Levels;
static partial class Program
{
    // A level's mesh loads' reads (mesh sets, LOD buffers, shader blocks, textures) in order, plain or with the rest
    // decoded ahead on worker threads.
    static void RunAheadBench(AssetDatabase db, string level, bool ahead)
    {
        var meshes = LevelReader.Read(db, level).Meshes.Select(m => m.Mesh).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (ahead) db.RunOnWorker = work => Task.Run(work);
        var watch = Stopwatch.StartNew();
        using (var reading = ahead ? db.ReadAhead(meshes, _ => false, db.AheadBudget) : null)
        {
            long bytes = 0;
            var loaded = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var next in meshes)
            {
                var mesh = reading?.Take() ?? next;
                if (!db.Res.TryGetValue(mesh, out var res)) continue;
                var set = db.ReadMeshSet(res);
                foreach (var lod in set.Lods) bytes += db.GetLodBuffer(lod)?.Length ?? 0;
                if (set.Lods.FirstOrDefault() is not { } first) continue;
                var materials = db.Formats.Materials.Open(db, mesh, false, null);
                for (int s = 0; s < first.Sections.Count; s++)
                    foreach (var t in materials.Candidates(first.Sections[s], s, out _))
                        if (loaded.Add(t) && db.Res.TryGetValue(t, out var tex) && db.IsTexture(tex)) bytes += db.GetChunkData(db.ReadTexture(tex).ChunkId)?.Length ?? 0;
            }
            Console.WriteLine($"{meshes.Count} meshes, {bytes / (1024 * 1024)} MB read {(ahead ? "with" : "without")} decoding ahead: {watch.Elapsed.TotalSeconds:0.0}s");
        }
    }
}
