using System;
using System.IO;
using Frostbite;
using Frostbite.Resources;
static partial class Program
{
    /// <summary>atlasframe {res} {frame} {out.ppm} - one atlas frame, colour over grey by its alpha.</summary>
    static void RunAtlasFrame(AssetDatabase db, string name, int frame, string output)
    {
        var atlas = AtlasTexture.Read(db.GetResData(db.Res[name]));
        var (across, down) = Environment.GetEnvironmentVariable("WHOLE") == "1" ? (1, 1) : atlas.Layout(name);
        var rgba = atlas.Frame(db.GetChunkData(atlas.ChunkId), across, down, frame, 128, out int w, out int h);
        Console.WriteLine($"{name}: {atlas.Width}x{atlas.Height} layout {across}x{down}, frame {w}x{h}");
        using var f = File.Create(output);
        var head = System.Text.Encoding.ASCII.GetBytes($"P6\n{w * 2} {h}\n255\n");
        f.Write(head);
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++) { int o = (y * w + x) * 4; float a = rgba[o + 3] / 255f; for (int c = 0; c < 3; c++) f.WriteByte((byte)(rgba[o + c] * a + 60 * (1 - a))); }
            for (int x = 0; x < w; x++) { int o = (y * w + x) * 4; f.WriteByte(rgba[o + 3]); f.WriteByte(rgba[o + 3]); f.WriteByte(rgba[o + 3]); }
        }
    }
}
