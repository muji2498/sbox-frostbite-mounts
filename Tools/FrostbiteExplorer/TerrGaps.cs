using System;
using System.Linq;
using System.Collections.Generic;
using Frostbite;
static partial class Program
{
    /// <summary>terrgaps {level} [outdir] - the inline terrain tiles' records: the bytes between one tile's heights and the next tile; with outdir, a few gaps as raw bytes.</summary>
    static void RunTerrGaps(AssetDatabase db, string level, string outDir)
    {
        var lr = Frostbite.Levels.LevelReader.Read(db, level);
        var terrain = db.GetPartition(lr.Terrain).Root;
        var tree = db.GetResData(db.ResByRid[(ulong)terrain["TerrainStreamingTreeResource"]]);
        const int W = 137, bytes = W * W * 2;
        var starts = new List<(int Offset, float X, float Z, float Size)>();
        for (int o = 0x88; o + 30 + bytes <= tree.Length; o++)
        {
            if (BitConverter.ToUInt32(tree, o + 24) != 0x10000) continue;
            float x0 = BitConverter.ToSingle(tree, o), z0 = BitConverter.ToSingle(tree, o + 8), x1 = BitConverter.ToSingle(tree, o + 12), z1 = BitConverter.ToSingle(tree, o + 20);
            float size = MathF.Round(x1 - x0);
            if (!(size >= 16 && size <= 65536) || MathF.Abs((z1 - z0) - size) > 0.01f || !float.IsFinite(x0)) continue;
            starts.Add((o, x0, z0, size));
            o += 28 + bytes;
        }
        Console.WriteLine($"tree {tree.Length} bytes, {starts.Count} tiles, first at {starts[0].Offset:X}, byte 28 values: {string.Join(",", starts.Select(s => tree[s.Offset + 28]).Distinct())}");
        var gaps = new List<int>();
        for (int i = 0; i + 1 < starts.Count; i++) gaps.Add(starts[i + 1].Offset - (starts[i].Offset + 29 + bytes));
        gaps.Add(tree.Length - (starts[^1].Offset + 29 + bytes));
        foreach (var g in gaps.GroupBy(g => g).OrderByDescending(g => g.Count()).Take(15)) Console.WriteLine($"  gap {g.Key}: {g.Count()} tiles");
        if (outDir == null) return;
        int k = 0;
        for (int i = 0; i < starts.Count && k < 12; i++)
        {
            if (gaps[i] < 3000 || gaps[i] > 1_000_000) continue;
            var gap = tree.Skip(starts[i].Offset + 29 + bytes).Take(gaps[i]).ToArray();
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(outDir, $"gap{k}.bin"), gap);
            Console.WriteLine($"gap{k++} after tile at {starts[i].X},{starts[i].Z} size {starts[i].Size}: {gap.Length} bytes, distinct {gap.Distinct().Count()}, first {BitConverter.ToString(gap.Take(40).ToArray())}");
        }
    }
}
