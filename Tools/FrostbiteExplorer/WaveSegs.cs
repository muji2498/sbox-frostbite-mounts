using System;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    /// <summary>wavesegs {wave} [var] - a variation's segments and the bytes at each one's offset.</summary>
    static void RunWaveSegs(AssetDatabase db, string name, int vi)
    {
        var root = db.GetPartition(name).Root;
        var segs = root.GetArray("Segments").OfType<EbxObject>().ToList();
        var chunks = root.GetArray("Chunks").OfType<EbxObject>().ToList();
        var v = root.GetArray("RuntimeVariations").OfType<EbxObject>().ElementAt(vi);
        Console.WriteLine(string.Join(" ", v.Fields.Select(kv => $"{kv.Key}={kv.Value}")));
        var data = db.GetChunkData((Guid)chunks[Convert.ToInt32(v["ChunkIndex"])]["ChunkId"]);
        Console.WriteLine($"chunk {data.Length} bytes; chunks {chunks.Count}");
        int first = Convert.ToInt32(v["FirstSegmentIndex"]), count = Convert.ToInt32(v["SegmentCount"]);
        foreach (var s in segs.Skip(first).Take(count))
        {
            int off = Convert.ToInt32(s["SamplesOffset"]);
            Console.WriteLine($"seg off {off} len {s["SegmentLength"]}: {string.Join(" ", data.Skip(off).Take(20).Select(b => b.ToString("x2")))}");
        }
    }
}
