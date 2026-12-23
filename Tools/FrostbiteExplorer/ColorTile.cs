using System;
using System.IO;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>colortile {res} {record offset hex} {byte start} {blocks across} {out.ppm} - decode BC1 blocks in a chunk to an image.</summary>
    static void RunColorTile(AssetDatabase db, string name, int at, int start, int across, string output)
    {
        var d = db.GetResData(db.Res[name]);
        var c = db.GetChunkData(new Guid(new ReadOnlySpan<byte>(d, at + 4, 16)));
        int blocks = (c.Length - start) / 8, down = blocks / across, w = across * 4, h = down * 4;
        var px = new byte[w * h * 3];
        static (int, int, int) C565(int v) => (((v >> 11) & 31) * 255 / 31, ((v >> 5) & 63) * 255 / 63, (v & 31) * 255 / 31);
        for (int by = 0; by < down; by++)
            for (int bx = 0; bx < across; bx++)
            {
                int o = start + (by * across + bx) * 8;
                int a = BitConverter.ToUInt16(c, o), b = BitConverter.ToUInt16(c, o + 2);
                var ca = C565(a); var cb = C565(b);
                var pal = new (int, int, int)[4];
                pal[0] = ca; pal[1] = cb;
                if (a > b) { pal[2] = ((2 * ca.Item1 + cb.Item1) / 3, (2 * ca.Item2 + cb.Item2) / 3, (2 * ca.Item3 + cb.Item3) / 3); pal[3] = ((ca.Item1 + 2 * cb.Item1) / 3, (ca.Item2 + 2 * cb.Item2) / 3, (ca.Item3 + 2 * cb.Item3) / 3); }
                else { pal[2] = ((ca.Item1 + cb.Item1) / 2, (ca.Item2 + cb.Item2) / 2, (ca.Item3 + cb.Item3) / 2); pal[3] = (0, 0, 0); }
                uint idx = BitConverter.ToUInt32(c, o + 4);
                for (int i = 0; i < 16; i++)
                {
                    var p = pal[(idx >> (2 * i)) & 3];
                    int x = bx * 4 + i % 4, y = by * 4 + i / 4, q = (y * w + x) * 3;
                    px[q] = (byte)p.Item1; px[q + 1] = (byte)p.Item2; px[q + 2] = (byte)p.Item3;
                }
            }
        using var f = File.Create(output);
        var head = System.Text.Encoding.ASCII.GetBytes($"P6\n{w} {h}\n255\n");
        f.Write(head); f.Write(px);
        Console.WriteLine($"{w}x{h} written; mean rgb {px.Where((_, i) => i % 3 == 0).Average(x => x):F0} {px.Where((_, i) => i % 3 == 1).Average(x => x):F0} {px.Where((_, i) => i % 3 == 2).Average(x => x):F0}");
    }
}
