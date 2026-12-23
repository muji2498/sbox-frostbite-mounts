using System;
using System.Linq;
using System.Collections.Generic;
using Frostbite;
static partial class Program
{
    /// <summary>terrflags {level} - inline terrain tile records by the flag word after their box, and the heights of the flagged ones.</summary>
    static void RunTerrFlags(AssetDatabase db, string level)
    {
        var lr = Frostbite.Levels.LevelReader.Read(db, level);
        var terrain = db.GetPartition(lr.Terrain).Root;
        var tree = db.GetResData(db.ResByRid[(ulong)terrain["TerrainStreamingTreeResource"]]);
        float scale = BitConverter.ToSingle(tree, 0x2F) / 65536f;
        const int W = 137, bytes = W * W * 2;
        var byFlag = new Dictionary<uint, int>();
        for (int o = 0x88; o + 30 + bytes <= tree.Length; o++)
        {
            uint flag = BitConverter.ToUInt32(tree, o + 24);
            if ((flag & 0xFFFF) != 0 || ((flag >> 16) & 0xFF) != 1) continue;
            float x0 = BitConverter.ToSingle(tree, o), y0 = BitConverter.ToSingle(tree, o + 4), z0 = BitConverter.ToSingle(tree, o + 8), x1 = BitConverter.ToSingle(tree, o + 12), y1 = BitConverter.ToSingle(tree, o + 16), z1 = BitConverter.ToSingle(tree, o + 20);
            float size = MathF.Round(x1 - x0);
            if (!(size >= 16 && size <= 65536) || MathF.Abs((z1 - z0) - size) > 0.01f || !float.IsFinite(x0) || !(y1 >= y0) || MathF.Abs(MathF.Log2(size) - MathF.Round(MathF.Log2(size))) > 1e-6f) continue;
            byFlag[flag] = (byFlag.TryGetValue(flag, out var c) ? c : 0) + 1;
            if (flag != 0x10000)
            {
                var h = Enumerable.Range(0, W * W).Select(i => BitConverter.ToUInt16(tree, o + 29 + i * 2)).ToArray();
                var groups = h.GroupBy(v => v).OrderByDescending(g => g.Count()).Take(3).Select(g => $"{g.Key}x{g.Count()}");
                Console.WriteLine($"flag {flag:X8} tile {x0},{z0} size {size} y {y0:0.0}-{y1:0.0} byte28 {tree[o + 28]} heights {h.Min() * scale:0.0}-{h.Max() * scale:0.0} zeros {h.Count(v => v == 0)} ffff {h.Count(v => v == 0xFFFF)} common {string.Join(" ", groups)}");
            }
            o += 28 + bytes;
        }
        foreach (var kv in byFlag) Console.WriteLine($"flag {kv.Key:X8}: {kv.Value} tiles");
    }
}
static partial class Program
{
    /// <summary>terrflagsall {index.tsv} - for every TerrainData, how many inline tile records carry each flag word.</summary>
    static void RunTerrFlagsAll(AssetDatabase db, string index)
    {
        foreach (var line in System.IO.File.ReadLines(index))
        {
            var f = line.Split('\t');
            if (f.Length < 3 || f[0] != "TerrainData") continue;
            try
            {
                var root = db.GetPartition(f[2])?.Root;
                if (root?["TerrainStreamingTreeResource"] is not ulong rid || !db.ResByRid.TryGetValue(rid, out var res)) continue;
                var tree = db.GetResData(res);
                var counts = new Dictionary<uint, int>();
                for (int o = 0x88; o + 30 <= tree.Length; o++)
                {
                    uint flag = BitConverter.ToUInt32(tree, o + 24);
                    if ((flag & 0xFFFF) != 0 || ((flag >> 16) & 0xFF) != 1) continue;
                    float x0 = BitConverter.ToSingle(tree, o), z0 = BitConverter.ToSingle(tree, o + 8), x1 = BitConverter.ToSingle(tree, o + 12), z1 = BitConverter.ToSingle(tree, o + 20);
                    float size = MathF.Round(x1 - x0);
                    if (!(size >= 16 && size <= 65536) || MathF.Abs((z1 - z0) - size) > 0.01f || !float.IsFinite(x0) || MathF.Abs(MathF.Log2(size) - MathF.Round(MathF.Log2(size))) > 1e-6f) continue;
                    counts[flag] = (counts.TryGetValue(flag, out var c) ? c : 0) + 1;
                }
                Console.WriteLine($"{f[2]}: {(counts.Count == 0 ? "no inline tiles" : string.Join(", ", counts.Select(kv => $"{kv.Key:X8} x{kv.Value}")))}");
            }
            catch (Exception e) { Console.WriteLine($"{f[2]}: {e.Message}"); }
        }
    }
}
