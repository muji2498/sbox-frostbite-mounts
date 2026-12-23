using System;
using System.Linq;
using Frostbite;
using Frostbite.Levels;
static partial class Program
{
    /// <summary>terrpits {level} - samples far below their neighbours (holes cut for tunnels?), with the values around them.</summary>
    static void RunTerrPits(AssetDatabase db, string level)
    {
        var lr = LevelReader.Read(db, level);
        var patches = TerrainReader.Read(db, lr.Terrain, lr.WorldSize);
        int pits = 0;
        var values = new System.Collections.Generic.Dictionary<float, int>();
        foreach (var p in patches)
        {
            int n = p.Samples;
            for (int y = 1; y < n - 1; y++) for (int x = 1; x < n - 1; x++)
            {
                float h = p.Heights[y * n + x];
                float around = new[] { p.Heights[y * n + x - 1], p.Heights[y * n + x + 1], p.Heights[(y - 1) * n + x], p.Heights[(y + 1) * n + x] }.Max();
                if (around - h < 15) continue;
                pits++;
                var key = MathF.Round(h, 1); values[key] = (values.TryGetValue(key, out var c0) ? c0 : 0) + 1;
                if (pits <= 15) Console.WriteLine($"pit at ({p.X + x * p.Size / (n - 1):0.0}, {p.Z + y * p.Size / (n - 1):0.0}) h {h:0.00} around {around:0.00} depth {p.Depth}");
            }
        }
        Console.WriteLine($"{pits} pits; commonest heights: {string.Join(", ", values.OrderByDescending(v => v.Value).Take(8).Select(v => $"{v.Key}x{v.Value}"))}");
        var zeros = patches.SelectMany(p => Enumerable.Range(0, p.Samples * p.Samples).Where(i => p.Heights[i] == 0).Select(i => (X: p.X + (i % p.Samples) * p.Size / (p.Samples - 1), Z: p.Z + (i / p.Samples) * p.Size / (p.Samples - 1), p.Size))).ToList();
        Console.WriteLine($"{zeros.Count} zero samples; by 50 m cell: " + string.Join(" ", zeros.GroupBy(z => ((int)MathF.Floor(z.X / 50) * 50, (int)MathF.Floor(z.Z / 50) * 50)).OrderByDescending(g => g.Count()).Take(20).Select(g => $"({g.Key.Item1},{g.Key.Item2})x{g.Count()} patch {g.Min(z => z.Size)}")));
        Console.WriteLine($"terrain min {patches.Min(p => p.Heights.Min()):0.00} max {patches.Max(p => p.Heights.Max()):0.00}");
    }
}
