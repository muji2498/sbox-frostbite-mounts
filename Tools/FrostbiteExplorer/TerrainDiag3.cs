using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>terraindiag3 {res} {rec} - an orphan tile vs every tile quadrant under 8 orientations: mean abs error, exact %.</summary>
    static void RunTerrainDiag3(AssetDatabase db, string name, int want)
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
        var me = tiles.First(t => t.id == $"{want}.0").h;
        var res = new List<(double err, string s)>();
        foreach (var (pid, ph) in tiles)
            for (int q = 0; q < 4; q++)
                for (int orient = 0; orient < 8; orient++)
                {
                    int cx = q == 1 || q == 2 ? 64 : 0, cy = q >= 2 ? 64 : 0; double err = 0; int ex = 0, n = 0;
                    for (int j = 0; j <= 64; j += 2) for (int i = 0; i <= 64; i += 2)
                    {
                        int a = i, b = j;
                        if ((orient & 1) != 0) a = 64 - a; if ((orient & 2) != 0) b = 64 - b; if ((orient & 4) != 0) (a, b) = (b, a);
                        int pv = ph[(2 + cy + b) * W + 2 + cx + a], cv = me[(2 + j * 2) * W + 2 + i * 2];
                        err += Math.Abs(pv - cv); n++; if (pv == cv) ex++;
                    }
                    res.Add((err / n / 64, $"{pid} q{q} o{orient}: err {err / n / 64:F2} m exact {100 * ex / n}%"));
                }
        foreach (var r in res.OrderBy(r => r.err).Take(8)) Console.WriteLine(r.s);
    }
}
