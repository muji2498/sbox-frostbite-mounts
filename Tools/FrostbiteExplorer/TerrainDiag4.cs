using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>terraindiag4 {res} - tiles vs tree nodes by height range (interior samples 2..130).</summary>
    static void RunTerrainDiag4(AssetDatabase db, string name)
    {
        var d = db.GetResData(db.Res[name]);
        float F(int o) => BitConverter.ToSingle(d, o);
        var nodes = new List<(int off, float s, float x, float z, float y0, float y1)>();
        for (int o = 0; o + 24 <= d.Length; o++)
        {
            float x0 = F(o), z0 = F(o + 8), x1 = F(o + 12), z1 = F(o + 20), s = x1 - x0;
            if (!(s >= 16 && s <= 16384) || Math.Abs((z1 - z0) - s) > 1e-3 || Math.Abs(x0) > 8192 || Math.Abs(z0) > 8192) continue;
            if (Math.Abs(x0 / s - Math.Round(x0 / s)) > 1e-4 || Math.Abs(z0 / s - Math.Round(z0 / s)) > 1e-4) continue;
            float y0 = F(o + 4), y1 = F(o + 16);
            if (!(y1 >= y0) || y0 < -2000 || y1 > 5000 || y0 == x0) continue;
            nodes.Add((o, s, x0, z0, y0, y1));
        }
        const int W = 133, T = 37759, M = 4356;
        int rec = 0, hit = 0, tot = 0;
        for (int o = 0; o + 20 <= d.Length; o++)
        {
            uint size = BitConverter.ToUInt32(d, o);
            if (size < T || size > 4_000_000) continue;
            var g = new Guid(new ReadOnlySpan<byte>(d, o + 4, 16));
            if (!db.Chunks.ContainsKey(g)) continue;
            o += 19;
            bool pack = size >= 4 * T && (size - 4 * T) % M == 0;
            var c = db.GetChunkData(g);
            for (int k = 0; k < (pack ? 4 : 1); k++)
            {
                int lo = int.MaxValue, hi = 0;
                for (int j = 2; j <= 130; j++) for (int i = 2; i <= 130; i++) { int v = BitConverter.ToUInt16(c, k * T + (j * W + i) * 2); lo = Math.Min(lo, v); hi = Math.Max(hi, v); }
                float l = lo / 64f, h = hi / 64f; tot++;
                var m = nodes.Where(n => Math.Abs(n.y0 - l) < 0.02 && Math.Abs(n.y1 - h) < 0.02).ToList();
                if (m.Count > 0) hit++;
                if (rec < 45) Console.WriteLine($"{rec}.{k} {l:F2}..{h:F2} -> " + string.Join(" ", m.Take(3).Select(n => $"[{n.s} {n.x},{n.z} @{n.off:X}]")));
            }
            rec++;
        }
        Console.WriteLine($"{nodes.Count} nodes, {hit}/{tot} tiles matched a node's range");
    }
}
