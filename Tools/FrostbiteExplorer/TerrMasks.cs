using System;
using System.Linq;
using System.Collections.Generic;
using Frostbite;
static partial class Program
{
    /// <summary>terrmasks {level} {width} [outdir] - the terrain's payload chunks by what follows their heights; with outdir, the first few tails as raw bytes.</summary>
    static void RunTerrMasks(AssetDatabase db, string level, int width, string outDir)
    {
        var lr = Frostbite.Levels.LevelReader.Read(db, level);
        var terrain = db.GetPartition(lr.Terrain).Root;
        var res = db.ResByRid[(ulong)terrain["TerrainStreamingTreeResource"]];
        var tree = db.GetResData(res);
        var chunks = new List<byte[]>();
        for (int o = 0; o + 20 <= tree.Length; o++)
        {
            uint size = BitConverter.ToUInt32(tree, o);
            if (size < 1000 || size > 4_000_000) continue;
            var guid = new Guid(new ReadOnlySpan<byte>(tree, o + 4, 16));
            if (!db.Chunks.ContainsKey(guid)) continue;
            o += 19;
            chunks.Add(db.GetChunkData(guid));
        }
        int tileBytes = width * width * 2;
        Console.WriteLine($"{chunks.Count} chunks, tile {tileBytes} bytes");
        foreach (var g in chunks.GroupBy(c => c.Length).OrderByDescending(g => g.Count()))
            Console.WriteLine($"  {g.Count(),5} x {g.Key} bytes: after one tile {g.Key - tileBytes}, after four {g.Key - 4 * tileBytes}");
        if (outDir == null) return;
        int k = 0;
        foreach (var c in chunks.Where(c => c.Length > tileBytes && c.Length < 4 * tileBytes).Take(6))
        {
            var tail = c.Skip(tileBytes).ToArray();
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(outDir, $"tail{k++}.bin"), tail);
            Console.WriteLine($"tail{k - 1}: {tail.Length} bytes, distinct {tail.Distinct().Count()}, first {BitConverter.ToString(tail.Take(32).ToArray())}");
        }
    }
}
