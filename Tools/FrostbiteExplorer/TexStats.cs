using System;
using System.Linq;
using Frostbite;
using Frostbite.Resources;

static partial class Program
{
    /// <summary>texstats {texture...} - each texture's saturation, purity and mean colour (see TextureStats).</summary>
    static void RunTexStats(AssetDatabase db, string[] names)
    {
        if (names.Length == 1 && names[0] == "@all")
        {
            var all = new System.Collections.Generic.List<(string, float)>();
            foreach (var key in db.Res.Keys)
            {
                if (!key.EndsWith("_d") || key.StartsWith("ui/") || key.StartsWith("fx/")) continue;
                try
                {
                    var tt = db.ReadTexture(db.Res[key]);
                    var dd = db.GetChunkData(tt.ChunkId);
                    if (TextureStats.Correlation(tt, dd) is { } c) all.Add((key, c));
                }
                catch { }
            }
            Console.WriteLine($"{all.Count} colour maps");
            foreach (var cut in new[] { 0f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f, 0.7f }) Console.WriteLine($"  below {cut}: {all.Count(x => x.Item2 < cut)}");
            foreach (var (k, c) in all.OrderBy(x => x.Item2).Take(120)) Console.WriteLine($"  {c:0.00} {k}");
            return;
        }
        foreach (var name in names)
        {
            if (!db.Res.TryGetValue(name, out var res)) { Console.WriteLine($"{name}: no res"); continue; }
            var t = db.ReadTexture(res);
            var data = db.GetChunkData(t.ChunkId);
            var m = TextureStats.Mean(t, data);
            Console.WriteLine($"{name}: corr {TextureStats.Correlation(t, data):0.00} sat {TextureStats.Saturation(t, data):0.00} pure {TextureStats.Purity(t, data):0.00} mean {m?.R:0.00} {m?.G:0.00} {m?.B:0.00}");
        }
    }
}
