using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>treespikes {terrain} - height samples standing far off their four neighbours in a SWBF2 tree's inline tiles: where in the tile, and their raw values.</summary>
    static void RunTreeSpikes(AssetDatabase db, string terrainName)
    {
        var tree = db.GetResData(db.ResByRid[(ulong)db.GetPartition(terrainName).Root["TerrainStreamingTreeResource"]]);
        const int w = 137;
        var tiles = new List<(float X, float Z, float Size, int Data)>();
        for (int o = 0x88; o + 30 + w * w * 2 <= tree.Length; o++)
        {
            if (BitConverter.ToUInt32(tree, o + 24) != 0x10000) continue;
            float x0 = BitConverter.ToSingle(tree, o), z0 = BitConverter.ToSingle(tree, o + 8), x1 = BitConverter.ToSingle(tree, o + 12), z1 = BitConverter.ToSingle(tree, o + 20);
            float size = MathF.Round(x1 - x0);
            if (!(size >= 16 && size <= 65536) || MathF.Abs((z1 - z0) - size) > 0.01f || MathF.Abs(MathF.Log2(size) - MathF.Round(MathF.Log2(size))) > 1e-6f) continue;
            tiles.Add((x0, z0, size, o + 30));
            o += 28 + w * w * 2;
        }
        int shift = int.Parse(Environment.GetEnvironmentVariable("SHIFT") ?? "1"); int V(int data, int c, int r) => tree[data + (r * w + c) * 2 + shift] | tree[data + (r * w + c) * 2 + shift + 1] << 8;
        var colMod = new int[8]; var rowMod = new int[8]; var bySize = new Dictionary<float, (int spikes, int samples)>();
        int shown = 0, total = 0;
        foreach (var t in tiles)
        {
            int spikes = 0;
            for (int r = 1; r < w - 1; r++)
                for (int c = 1; c < w - 1; c++)
                {
                    int v = V(t.Data, c, r);
                    float around = (V(t.Data, c - 1, r) + V(t.Data, c + 1, r) + V(t.Data, c, r - 1) + V(t.Data, c, r + 1)) / 4f;
                    if (MathF.Abs(v - around) / 64f < 4) continue;
                    spikes++; colMod[c % 8]++; rowMod[r % 8]++;
                    if (t.Size == 64 && shown++ < 6) { Console.WriteLine($"-- tile 64 at {t.X},{t.Z} c{c} r{r}"); for (int rr = Math.Max(0, r - 2); rr <= Math.Min(w - 1, r + 2); rr++) Console.WriteLine("   " + string.Join(" ", Enumerable.Range(Math.Max(0, c - 6), 13).Where(cc => cc < w).Select(cc => V(t.Data, cc, rr).ToString("X4")))); }
                    if (false) Console.WriteLine($"tile {t.Size} at {t.X},{t.Z} c{c} r{r}: {v:X4} around {V(t.Data, c - 1, r):X4} {V(t.Data, c + 1, r):X4} {V(t.Data, c, r - 1):X4} {V(t.Data, c, r + 1):X4} ({(v - around) / 64f:0.0} m)");
                }
            var s = bySize.GetValueOrDefault(t.Size); bySize[t.Size] = (s.spikes + spikes, s.samples + (w - 2) * (w - 2));
            total += spikes;
        }
        Console.WriteLine($"{tiles.Count} tiles, {total} samples over 4 m off their neighbours");
        foreach (var (size, (sp, n)) in bySize.OrderByDescending(k => k.Key)) Console.WriteLine($"  size {size}: {sp} of {n} ({100.0 * sp / n:0.00}%)");
        Console.WriteLine("col mod 8: " + string.Join(" ", colMod) + "   row mod 8: " + string.Join(" ", rowMod));
    }
}
