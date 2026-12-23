using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>treetiles {terrain} - every box header in a terrain tree (min x y z, max x y z; a square in x and z), with the bytes
    /// after it and the gap to the next.</summary>
    static void RunTreeTiles(AssetDatabase db, string terrainName)
    {
        var tree = db.GetResData(db.ResByRid[(ulong)db.GetPartition(terrainName).Root["TerrainStreamingTreeResource"]]);
        float F(int o) => BitConverter.ToSingle(tree, o);
        var found = new List<int>();
        for (int o = 0x88; o + 24 <= tree.Length; o += 2)
        {
            float x0 = F(o), y0 = F(o + 4), z0 = F(o + 8), x1 = F(o + 12), y1 = F(o + 16), z1 = F(o + 20);
            float size = x1 - x0;
            if (!(size >= 16 && size <= 16384) || Math.Abs((z1 - z0) - size) > 0.01f || !(y1 >= y0) || Math.Abs(x0) > 20000 || Math.Abs(z0) > 20000 || !float.IsFinite(y0) || Math.Abs(y0) > 20000) continue;
            if (Math.Abs(Math.Log2(size) - Math.Round(Math.Log2(size))) > 1e-6) continue;
            found.Add(o); o += 22;
        }
        Console.WriteLine($"{found.Count} boxes; sizes " + string.Join(" ", found.GroupBy(o => F(o + 12) - F(o)).OrderByDescending(g => g.Key).Select(g => $"{g.Key}:{g.Count()}")));
        Console.WriteLine("gaps " + string.Join(" ", found.Zip(found.Skip(1), (a, b) => b - a).GroupBy(g => g).OrderByDescending(g => g.Count()).Take(10).Select(g => $"{g.Key}x{g.Count()}")));
        for (int i = 0; i + 1 < found.Count; i++)
            if (found[i + 1] - found[i] != 79898) Console.WriteLine($"  break after #{i} @{found[i]:X8} size {F(found[i] + 12) - F(found[i])} -> @{found[i + 1]:X8} gap {found[i + 1] - found[i]}");
        foreach (var o in found.Take(3).Concat(found.Skip(found.Count - 4)))
            Console.WriteLine($"  @{o:X8} x {F(o)}..{F(o + 12)} z {F(o + 8)}..{F(o + 20)} y {F(o + 4):0.##}..{F(o + 16):0.##} then {BitConverter.ToString(tree, o + 24, 8)}");
    }
}
