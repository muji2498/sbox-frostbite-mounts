using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Resources;
static partial class Program
{
    static void RunTex(AssetDatabase db, string[] args)
    {
        var fmts = new Dictionary<string, int>(); var types = new Dictionary<TextureType, int>(); int ok = 0, mismatch = 0, missing = 0, partial = 0; var rnd = new Random(2);
        foreach (var r in db.Res.Values.Where(r => db.IsTexture(r)).OrderBy(_ => rnd.Next()).Take(int.Parse(args[1])))
        {
            var t = db.ReadTexture(r);
            fmts[t.FormatName] = fmts.GetValueOrDefault(t.FormatName) + 1; types[t.Type] = types.GetValueOrDefault(t.Type) + 1;
            db.Chunks.TryGetValue(t.ChunkId, out var ci);
            var data = db.GetChunkData(t.ChunkId);
            if (data == null) { missing++; continue; }
            long expected = 0; for (int i = 0; i < t.MipCount; i++) expected += t.MipSizes[i];
            long calc = 0; int w = t.Width, h = t.Height; for (int i = 0; i < t.MipCount; i++) { calc += TextureResource.MipSize(t.Format, Math.Max(1, w >> i), Math.Max(1, h >> i)) * Math.Max(1, (int)t.SliceCount); }
            if (data.Length == expected) ok++; else { if (mismatch++ < 8) Console.WriteLine($"{r.Name} {t.Type} {t.FormatName} {t.Width}x{t.Height} mips {t.MipCount} first {t.FirstMip} slices {t.SliceCount} data {data.Length} expected {expected} calc {calc} chunkSize {t.ChunkSize} logical {ci?.LogicalOffset}/{ci?.LogicalSize} raw {ci?.Data.IsRaw}"); }
            if (ok == 1 && data.Length == expected) Console.WriteLine($"OK example {r.Name} {t.FormatName} {t.Width}x{t.Height} mips {t.MipCount} sizes {string.Join(",", t.MipSizes.Take(t.MipCount))} calc {calc}");
        }
        Console.WriteLine($"ok {ok} mismatch {mismatch} missing {missing}");
        Console.WriteLine(string.Join(" ", fmts.OrderByDescending(k => k.Value).Select(k => $"{k.Key}:{k.Value}")));
        Console.WriteLine(string.Join(" ", types.Select(k => $"{k.Key}:{k.Value}")));
    }
}
