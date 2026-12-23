using System;
using System.IO;
using Frostbite;
static partial class Program
{
    /// <summary>texdds {texture} {out.dds} - a BC7 texture's top mip as a DDS file.</summary>
    static void RunTexDds(AssetDatabase db, string name, string path)
    {
        var t = db.ReadTexture(db.Res[name]);
        var data = db.GetChunkData(t.ChunkId);
        int w = t.Width, h = t.Height, size = Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * 16;
        using var f = new BinaryWriter(File.Create(path));
        f.Write(0x20534444u); f.Write(124u); f.Write(0x81007u); f.Write((uint)h); f.Write((uint)w); f.Write((uint)size); f.Write(0u); f.Write(1u);
        for (int i = 0; i < 11; i++) f.Write(0u);
        f.Write(32u); f.Write(4u); f.Write(0x30315844u); for (int i = 0; i < 5; i++) f.Write(0u);
        f.Write(0x1000u); for (int i = 0; i < 4; i++) f.Write(0u);
        f.Write(t.FormatName.Contains("SRGB") ? 99u : 98u); f.Write(3u); f.Write(0u); f.Write(1u); f.Write(0u);
        f.Write(data, 0, Math.Min(size, data.Length));
        Console.WriteLine($"{t.FormatName} {w}x{h}");
    }
}
