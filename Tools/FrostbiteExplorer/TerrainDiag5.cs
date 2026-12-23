using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>terraindiag5 {res} - for each tile, which tiles share its +x and +y seams (5 overlapping samples, exact).</summary>
    static void RunTerrainDiag5(AssetDatabase db, string name)
    {
        var d = db.GetResData(db.Res[name]);
        const int W = 133, T = 37759, M = 4356;
        var tiles = new List<(string id, ushort[] h)>();
        int rec = 0;
        for (int o = 0; o + 20 <= d.Length; o++)
        {
            uint size = BitConverter.ToUInt32(d, o);
            if (size < T || size > 4_000_000) continue;
            var g = new Guid(new ReadOnlySpan<byte>(d, o + 4, 16));
            if (!db.Chunks.ContainsKey(g)) continue;
            o += 19;
            bool pack = size >= 4 * T && (size - 4 * T) % M == 0;
            var c = db.GetChunkData(g);
            for (int k = 0; k < (pack ? 4 : 1); k++) { var h = new ushort[W * W]; Buffer.BlockCopy(c, k * T, h, 0, W * W * 2); tiles.Add(($"{rec}.{k}", h)); }
            rec++;
        }
        bool SeamX(ushort[] a, ushort[] b) { for (int y = 0; y < W; y++) for (int k = 0; k < 5; k++) if (a[y * W + 128 + k] != b[y * W + k]) return false; return true; }
        bool SeamY(ushort[] a, ushort[] b) { for (int k = 0; k < 5; k++) for (int x = 0; x < W; x++) if (a[(128 + k) * W + x] != b[k * W + x]) return false; return true; }
        bool Flat(ushort[] a) => a.All(v => v == a[0]);
        foreach (var (id, h) in tiles.Take(int.Parse(Environment.GetEnvironmentVariable("TAKE") ?? "40")))
        {
            if (Flat(h)) { Console.WriteLine($"{id}: flat"); continue; }
            var px = tiles.Where(t => t.id != id && SeamX(h, t.h)).Select(t => t.id).Take(4);
            var py = tiles.Where(t => t.id != id && SeamY(h, t.h)).Select(t => t.id).Take(4);
            Console.WriteLine($"{id}: +x [{string.Join(" ", px)}] +y [{string.Join(" ", py)}]");
        }
    }
}
