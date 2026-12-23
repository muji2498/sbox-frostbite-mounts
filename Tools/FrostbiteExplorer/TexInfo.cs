using System;
using Frostbite;
static partial class Program
{
    static void RunTexInfo(AssetDatabase db, string[] names)
    {
        foreach (var n in names)
        {
            if (!db.Res.TryGetValue(n, out var r)) { Console.WriteLine($"{n}: no res"); continue; }
            var t = db.ReadTexture(r);
            Console.WriteLine($"{n}: {t.Type} {t.FormatName} {t.Width}x{t.Height} layers {t.Layers} mips {t.MipCount} pf {t.PixelFormat} flags {t.Flags:X} group {t.TextureGroup}");
            { var c = db.GetChunkData(t.ChunkId); Console.WriteLine($"   chunk {t.ChunkId} indexed {db.Chunks.ContainsKey(t.ChunkId)} data {c?.Length.ToString() ?? "null"}" + (db.Chunks.TryGetValue(t.ChunkId, out var ci) ? $" ref {ci.Data}" : "")); }
        }
    }
}
