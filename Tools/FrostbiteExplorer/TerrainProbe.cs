using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>terrainprobe {terrain} - a terrain's streaming tree: size, its start as floats, and every chunk id in it with the
    /// word before it and the chunk's size.</summary>
    static void RunTerrainProbe(AssetDatabase db, string terrainName)
    {
        var terrain = db.GetPartition(terrainName).Root;
        var rid = (ulong)terrain["TerrainStreamingTreeResource"];
        var res = db.ResByRid[rid];
        var tree = db.GetResData(res);
        Console.WriteLine($"tree {res.Name} {tree.Length} bytes, meta {BitConverter.ToString(res.ResMeta ?? Array.Empty<byte>())}");
        for (int o = 0; o < Math.Min(tree.Length, 0x100); o += 16)
            Console.WriteLine($"  {o:X4}: " + string.Join(" ", Enumerable.Range(0, 4).Where(k => o + k * 4 + 4 <= tree.Length).Select(k => BitConverter.ToUInt32(tree, o + k * 4).ToString("X8"))) + "   " +
                string.Join(" ", Enumerable.Range(0, 4).Where(k => o + k * 4 + 4 <= tree.Length).Select(k => BitConverter.ToSingle(tree, o + k * 4).ToString("0.###").PadLeft(10))));
        var hits = new List<(int Offset, uint Before, int Size)>();
        for (int o = 0; o + 16 <= tree.Length; o++)
        {
            var g = new Guid(new ReadOnlySpan<byte>(tree, o, 16));
            if (!db.Chunks.ContainsKey(g)) continue;
            int size = -1; try { size = db.GetChunkData(g)?.Length ?? -1; } catch { }
            hits.Add((o, o >= 4 ? BitConverter.ToUInt32(tree, o - 4) : 0, size));
            o += 15;
        }
        Console.WriteLine($"{hits.Count} chunk ids; first at {hits.FirstOrDefault().Offset:X}, strides {string.Join(",", hits.Zip(hits.Skip(1), (a, b) => b.Offset - a.Offset).GroupBy(x => x).OrderByDescending(x => x.Count()).Take(5).Select(x => $"{x.Key}x{x.Count()}"))}");
        Console.WriteLine("sizes: " + string.Join("  ", hits.GroupBy(h => h.Size).OrderByDescending(x => x.Count()).Take(12).Select(x => $"{x.Key}x{x.Count()}")));
        foreach (var h in hits.Take(8)) Console.WriteLine($"  @{h.Offset:X} before {h.Before:X8} ({h.Before}) size {h.Size}");
    }
}
