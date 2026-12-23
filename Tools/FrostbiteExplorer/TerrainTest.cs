using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Levels;
static partial class Program
{
    /// <summary>terraintest {level} {terrain} - patches, and terrain height vs the level's trees (which stand on it), for both row directions.</summary>
    static void RunTerrainTest(AssetDatabase db, string level)
    {
        var lr = LevelReader.Read(db, level);
        Console.WriteLine($"terrain {lr.Terrain} world {lr.WorldSize} transform {lr.TerrainTransform}");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var patches = TerrainReader.Read(db, lr.Terrain, lr.WorldSize, out var report); Console.WriteLine(report);
        Console.WriteLine($"{patches.Count} patches in {sw.ElapsedMilliseconds} ms; by size: " + string.Join(" ", patches.GroupBy(p => p.Size).OrderByDescending(g => g.Key).Select(g => $"{g.Key}:{g.Count()}")));
        var trees = lr.Meshes.Where(m => m.Mesh.Contains("vegetation")).Select(m => m.Transform.Translation).ToList();
        if (trees.Count < 20) { trees = lr.PlayerSpawns.Select(s => s.Translation).ToList(); Console.WriteLine($"no trees: {trees.Count} spawns stand in"); }
        // heightmap image (PGM): world -> 1024 px, trees as white dots
        {
            int N = 1024; var img = new byte[N * N]; float ws = lr.WorldSize;
            float lo = patches.SelectMany(p => p.Heights).Min(), hi = patches.SelectMany(p => p.Heights).Max();
            foreach (var p in patches.OrderByDescending(p => p.Size))
                for (int py = (int)((p.Z + ws / 2) / ws * N); py < (int)((p.Z + p.Size + ws / 2) / ws * N); py++)
                for (int px = (int)((p.X + ws / 2) / ws * N); px < (int)((p.X + p.Size + ws / 2) / ws * N); px++)
                {
                    if (px < 0 || py < 0 || px >= N || py >= N) continue;
                    float wx = px * ws / N - ws / 2, wz = py * ws / N - ws / 2;
                    int i = Math.Clamp((int)((wx - p.X) / p.Size * (p.Samples - 1)), 0, p.Samples - 1), j = Math.Clamp((int)((wz - p.Z) / p.Size * (p.Samples - 1)), 0, p.Samples - 1);
                    img[(N - 1 - py) * N + px] = (byte)(20 + 200 * (p.Heights[j * p.Samples + i] - lo) / Math.Max(1, hi - lo));
                }
            foreach (var t in trees) { int px = (int)((t.x + ws / 2) / ws * N), py = (int)((t.z + ws / 2) / ws * N); if (px >= 0 && py >= 0 && px < N && py < N) img[(N - 1 - py) * N + px] = 255; }
            var path = Environment.GetEnvironmentVariable("PGM");
            if (path != null) { using var f = System.IO.File.Create(path); var hdr = System.Text.Encoding.ASCII.GetBytes($"P5 {N} {N} 255\n"); f.Write(hdr); f.Write(img); }
        }
        {
            var pts = new List<(double h, double y)>();
            foreach (var t in trees)
            {
                var p = patches.Where(p => t.x >= p.X && t.x < p.X + p.Size && t.z >= p.Z && t.z < p.Z + p.Size).OrderBy(p => p.Size).FirstOrDefault();
                if (p == null) continue;
                float s = p.Size / (p.Samples - 1); int i = (int)((t.x - p.X) / s), j = (int)((t.z - p.Z) / s);
                pts.Add((p.Heights[j * p.Samples + i], t.y));
            }
            double mh = pts.Average(q => q.h), my = pts.Average(q => q.y);
            double a = pts.Sum(q => (q.h - mh) * (q.y - my)) / pts.Sum(q => (q.h - mh) * (q.h - mh)), b = my - a * mh;
            var res = pts.Select(q => Math.Abs(q.y - (a * q.h + b))).OrderBy(v => v).ToList();
            Console.WriteLine($"fit tree = {a:F4} * h + {b:F2}  (raw scale {a / 64:F6}); median residual {res[res.Count / 2]:F2}");
        }
        var ty = trees.Select(t => t.y).OrderBy(v => v).ToList();
        var hy = patches.SelectMany(p => p.Heights).OrderBy(v => v).ToList();
        Console.WriteLine($"tree y {ty[0]:F1} / {ty[ty.Count/2]:F1} / {ty[^1]:F1}; terrain h {hy[0]:F1} / {hy[hy.Count/2]:F1} / {hy[^1]:F1}");
        Console.WriteLine($"tree x {trees.Min(t=>t.x):F0}..{trees.Max(t=>t.x):F0} z {trees.Min(t=>t.z):F0}..{trees.Max(t=>t.z):F0}");
        foreach (var swap in new[] { false, true }) foreach (var flipZ in new[] { false, true }) foreach (var flipX in new[] { false, true })
        {
            var errs = new List<double>();
            foreach (var t in trees)
            {
                float x = flipX ? -t.x : t.x, z = flipZ ? -t.z : t.z;
                if (swap) (x, z) = (z, x);
                var p = patches.Where(p => x >= p.X && x < p.X + p.Size && z >= p.Z && z < p.Z + p.Size).OrderBy(p => p.Size).FirstOrDefault();
                if (p == null) continue;
                float s = p.Size / (p.Samples - 1); int i = (int)((x - p.X) / s), j = (int)((z - p.Z) / s);
                errs.Add(t.y - p.Heights[j * p.Samples + i]);
            }
            errs.Sort(); var med = errs[errs.Count / 2]; var mad = errs.Select(e => Math.Abs(e - med)).OrderBy(e => e).ToList()[errs.Count / 2];
            Console.WriteLine($"   signed median {med:F2} MAD {mad:F2}");
            errs = errs.Select(e => Math.Abs(e)).OrderBy(e => e).ToList();
            Console.WriteLine($"swap {swap} flipX {flipX} flipZ {flipZ}: {errs.Count} trees, median |terrain - tree| {errs[errs.Count / 2]:F2} m, within 1m {errs.Count(e => e < 1) * 100 / errs.Count}%");
        }
    }
}
