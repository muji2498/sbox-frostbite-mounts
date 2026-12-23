using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Frostbite;
using Frostbite.Ui;
static partial class Program
{
    // A UI font's metrics, and a test string drawn from its outlines to a bitmap file.
    static void RunFont(AssetDatabase db, string name, string text, string output)
    {
        var font = UiLibrary.Of(db).Font(name);
        var lib = UiLibrary.Of(db);
        var fn = (System.Collections.IDictionary)typeof(UiLibrary).GetField("_fontNames", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(lib);
        var mf = (System.Collections.IDictionary)typeof(UiLibrary).GetField("_movieFonts", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(lib);
        if (font == null) { Console.WriteLine("no font"); return; }
        Console.WriteLine($"{font.Name} bold {font.Bold} italic {font.Italic} units {font.Units} ascent {font.Ascent} descent {font.Descent} leading {font.Leading} glyphs {font.Glyphs.Count} kerning {font.Kerning.Count}");
        Console.WriteLine("chars: " + new string(font.Glyphs.Keys.Where(c => c < 128).OrderBy(c => c).ToArray()));
        if (output == null) return;

        const float px = 64;
        float scale = px / font.Units;
        int height = (int)((font.Ascent + font.Descent) * scale) + 8;
        float pen = 4;
        var edges = new List<(Vector2 A, Vector2 B)>();
        char prev = '\0';
        foreach (var c in text)
        {
            if (!font.Glyphs.TryGetValue(c, out var g)) continue;
            if (font.Kerning.TryGetValue((prev, c), out var k)) pen += k * scale;
            var origin = new Vector2(pen, 4 + font.Ascent * scale);
            var at = origin;
            foreach (var s in g.Outline)
            {
                var to = origin + s.To * scale;
                if (s.Kind == UiPathKind.Line) edges.Add((at, to));
                else if (s.Kind == UiPathKind.Curve)
                {
                    var ctl = origin + s.Control * scale;
                    var last = at;
                    for (int i = 1; i <= 8; i++) { float t = i / 8f; var p = (1 - t) * (1 - t) * at + 2 * (1 - t) * t * ctl + t * t * to; edges.Add((last, p)); last = p; }
                }
                at = to;
            }
            pen += g.Advance * scale;
            prev = c;
        }
        int width = (int)pen + 4;
        var pixels = new byte[width * height];
        for (int y = 0; y < height; y++)
        {
            float sy = y + 0.5f;
            var xs = edges.Where(e => (e.A.y <= sy) != (e.B.y <= sy)).Select(e => e.A.x + (sy - e.A.y) / (e.B.y - e.A.y) * (e.B.x - e.A.x)).OrderBy(x => x).ToList();
            for (int i = 0; i + 1 < xs.Count; i += 2)
                for (int x = Math.Max(0, (int)xs[i]); x < Math.Min(width, (int)xs[i + 1]); x++) pixels[y * width + x] = 255;
        }
        WriteBmp(output, width, height, pixels);
        Console.WriteLine($"wrote {output} {width}x{height}");
    }

    static void WriteBmp(string path, int w, int h, byte[] grey)
    {
        int row = (w * 3 + 3) & ~3;
        using var f = new BinaryWriter(File.Create(path));
        f.Write((ushort)0x4D42); f.Write(54 + row * h); f.Write(0); f.Write(54);
        f.Write(40); f.Write(w); f.Write(h); f.Write((ushort)1); f.Write((ushort)24); f.Write(0); f.Write(row * h); f.Write(2835); f.Write(2835); f.Write(0); f.Write(0);
        for (int y = h - 1; y >= 0; y--)
        {
            for (int x = 0; x < w; x++) { byte v = grey[y * w + x]; f.Write(v); f.Write(v); f.Write(v); }
            for (int p = w * 3; p < row; p++) f.Write((byte)0);
        }
    }
}
