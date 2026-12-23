using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>terraindiag {res} - each tile in table order: its best exact match against an earlier tile's quadrant.</summary>
    static void RunTerrainDiag(AssetDatabase db, string name)
    {
        var d = db.GetResData(db.Res[name]);
        const int W = 133, T = 37759, M = 4356;
        var tiles = new List<(int rec, int k, ushort[] h)>();
        int rec = 0;
        for (int o = 0; o + 20 <= d.Length; o++)
        {
            uint size = BitConverter.ToUInt32(d, o);
            if (size < T || size > 4_000_000) continue;
            var g = new Guid(new ReadOnlySpan<byte>(d, o + 4, 16));
            if (!db.Chunks.ContainsKey(g)) continue;
            o += 19;
            bool single = (size - T) % M == 0, pack = size >= 4 * T && (size - 4 * T) % M == 0;
            var c = db.GetChunkData(g);
            int n = pack && !single ? 4 : single && !pack ? 1 : (pack ? -4 : 0);
            Console.Write($"rec {rec} size {size} {(single ? "S" : "")}{(pack ? "P" : "")} ");
            if (n == -4) n = 4; // ambiguous: treat as pack
            for (int k = 0; k < n; k++)
            {
                var h = new ushort[W * W]; Buffer.BlockCopy(c, k * T, h, 0, W * W * 2);
                string best = "none"; double bestF = 0;
                foreach (var (pr, pk, ph) in tiles)
                    for (int q = 0; q < 4; q++)
                    {
                        int cx = q == 1 || q == 2 ? 64 : 0, cy = q >= 2 ? 64 : 0, ex = 0, tot = 0;
                        for (int j = 0; j <= 64; j += 2) for (int i = 0; i <= 64; i += 2) { tot++; if (ph[(2 + cy + j) * W + 2 + cx + i] == h[(2 + j * 2) * W + 2 + i * 2]) ex++; }
                        double f = (double)ex / tot; if (f > bestF) { bestF = f; best = $"{pr}.{pk}q{q}"; }
                    }
                Console.Write($"[{k}: {best} {bestF:P0} v {h.Min()/64f:F0}..{h.Max()/64f:F0} c {h[(2+64)*W+2+64]/64f:F1} first {h[0]:X4} {h[1]:X4} {h[2]:X4}] ");
                tiles.Add((rec, k, h));
            }
            Console.WriteLine(); rec++;
        }
    }
}
