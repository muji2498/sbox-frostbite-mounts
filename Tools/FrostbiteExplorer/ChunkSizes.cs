using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>chunksizes {res} - (u32 size, chunk guid) records in a resource: how many of each size, and where.</summary>
    static void RunChunkSizes(AssetDatabase db, string name)
    {
        var d = db.GetResData(db.Res[name]);
        var recs = new System.Collections.Generic.List<(int o, uint size, long logical)>();
        for (int o = 0; o + 20 <= d.Length; o++)
        {
            var g = new Guid(new ReadOnlySpan<byte>(d, o + 4, 16));
            if (!db.Chunks.TryGetValue(g, out var c)) continue;
            recs.Add((o, BitConverter.ToUInt32(d, o), db.GetChunkData(g).Length));
            o += 19;
        }
        Console.WriteLine($"{recs.Count} records");
        foreach (var g in recs.GroupBy(r => (r.size, r.logical)).OrderByDescending(g => g.Count()).Take(20))
            Console.WriteLine($"  size {g.Key.size} chunk {g.Key.logical}: {g.Count()} first @{g.First().o:X}");
        Console.WriteLine("first 30: " + string.Join(" ", recs.Take(30).Select(r => $"{r.o:X}:{r.size}")));
    }
}
