using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>terraindiag2 {res} - each tile: every tile (anywhere in the table) whose quadrant it matches exactly.</summary>
    static void RunTerrainDiag2(AssetDatabase db, string name)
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
        int orphans = 0;
        foreach (var (id, h) in tiles)
        {
            var parents = new List<string>();
            foreach (var (pid, ph) in tiles)
            {
                if (pid == id) continue;
                for (int q = 0; q < 4; q++)
                {
                    int cx = q == 1 || q == 2 ? 64 : 0, cy = q >= 2 ? 64 : 0; bool ok = true;
                    for (int j = 0; j <= 64 && ok; j += 2) for (int i = 0; i <= 64 && ok; i += 2) if (ph[(2 + cy + j) * W + 2 + cx + i] != h[(2 + j * 2) * W + 2 + i * 2]) ok = false;
                    if (ok) parents.Add($"{pid}q{q}");
                }
            }
            if (parents.Count == 0) orphans++;
            if (parents.Count != 1 || Environment.GetEnvironmentVariable("ALL") != null) Console.WriteLine($"{id}: " + (parents.Count == 0 ? "ORPHAN" : string.Join(" ", parents.Take(6))));
        }
        Console.WriteLine($"{tiles.Count} tiles, {orphans} orphans");
    }
}
