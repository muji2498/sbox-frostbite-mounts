using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Frostbite;

static partial class Program
{
    /// <summary>texpng {texture} {out.png} [channel] - a BC1/BC3 texture's top mip as a PNG; a channel (r, g, b, a) alone as grey.</summary>
    static void RunTexPng(AssetDatabase db, string name, string path, string channel)
    {
        var t = db.ReadTexture(db.Res[name]);
        var data = db.GetChunkData(t.ChunkId);
        int w = t.Width, h = t.Height;
        bool bc3 = t.FormatName.Contains("BC3") || t.FormatName.Contains("DXT5");
        if (!bc3 && !t.FormatName.Contains("BC1") && !t.FormatName.Contains("DXT1")) { Console.WriteLine($"{t.FormatName} not handled"); return; }
        var px = new byte[w * h * 4];
        int block = bc3 ? 16 : 8, pos = 0;
        for (int by = 0; by < h; by += 4)
            for (int bx = 0; bx < w; bx += 4, pos += block)
            {
                var alpha = new byte[16];
                int c = pos;
                if (bc3)
                {
                    byte a0 = data[pos], a1 = data[pos + 1];
                    var pal = new int[8]; pal[0] = a0; pal[1] = a1;
                    for (int i = 2; i < 8; i++) pal[i] = a0 > a1 ? ((8 - i) * a0 + (i - 1) * a1) / 7 : i < 6 ? ((6 - i) * a0 + (i - 1) * a1) / 5 : i == 6 ? 0 : 255;
                    ulong bits = 0; for (int i = 0; i < 6; i++) bits |= (ulong)data[pos + 2 + i] << (8 * i);
                    for (int i = 0; i < 16; i++) alpha[i] = (byte)pal[(bits >> (3 * i)) & 7];
                    c = pos + 8;
                }
                else Array.Fill(alpha, (byte)255);
                ushort c0 = BitConverter.ToUInt16(data, c), c1 = BitConverter.ToUInt16(data, c + 2);
                (int r, int g, int b) Rgb(ushort v) => (((v >> 11) & 31) * 255 / 31, ((v >> 5) & 63) * 255 / 63, (v & 31) * 255 / 31);
                var p0 = Rgb(c0); var p1 = Rgb(c1);
                var cols = new (int r, int g, int b)[4];
                cols[0] = p0; cols[1] = p1;
                if (c0 > c1 || bc3) { cols[2] = ((2 * p0.r + p1.r) / 3, (2 * p0.g + p1.g) / 3, (2 * p0.b + p1.b) / 3); cols[3] = ((p0.r + 2 * p1.r) / 3, (p0.g + 2 * p1.g) / 3, (p0.b + 2 * p1.b) / 3); }
                else { cols[2] = ((p0.r + p1.r) / 2, (p0.g + p1.g) / 2, (p0.b + p1.b) / 2); cols[3] = (0, 0, 0); }
                uint idx = BitConverter.ToUInt32(data, c + 4);
                for (int i = 0; i < 16; i++)
                {
                    int x = bx + (i & 3), y = by + (i >> 2);
                    if (x >= w || y >= h) continue;
                    var col = cols[(idx >> (2 * i)) & 3];
                    int o = (y * w + x) * 4;
                    px[o] = (byte)col.r; px[o + 1] = (byte)col.g; px[o + 2] = (byte)col.b; px[o + 3] = alpha[i];
                }
            }

        // mean of each channel, then the picture
        double[] mean = new double[4];
        for (int i = 0; i < px.Length; i++) mean[i & 3] += px[i];
        Console.WriteLine($"{name} {t.FormatName} {w}x{h} mean r {mean[0] / (w * h):0} g {mean[1] / (w * h):0} b {mean[2] / (w * h):0} a {mean[3] / (w * h):0}");
        int ch = channel switch { "r" => 0, "g" => 1, "b" => 2, "a" => 3, _ => -1 };
        var raw = new byte[h * (w * 4 + 1)];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int o = (y * w + x) * 4, d = y * (w * 4 + 1) + 1 + x * 4;
                for (int k = 0; k < 4; k++) raw[d + k] = ch >= 0 ? (k == 3 ? (byte)255 : px[o + ch]) : k == 3 ? (byte)255 : px[o + k];
            }
        using var f = File.Create(path);
        f.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        void Chunk(string type, byte[] body)
        {
            var len = BitConverter.GetBytes(body.Length); Array.Reverse(len); f.Write(len);
            var all = System.Text.Encoding.ASCII.GetBytes(type).Concat(body).ToArray();
            f.Write(all);
            var crc = BitConverter.GetBytes(Crc(all)); Array.Reverse(crc); f.Write(crc);
        }
        var hdr = new byte[13];
        var bw = BitConverter.GetBytes(w); Array.Reverse(bw); bw.CopyTo(hdr, 0);
        var bh = BitConverter.GetBytes(h); Array.Reverse(bh); bh.CopyTo(hdr, 4);
        hdr[8] = 8; hdr[9] = 6;
        Chunk("IHDR", hdr);
        using (var ms = new MemoryStream())
        {
            using (var z = new ZLibStream(ms, CompressionLevel.Fastest, true)) z.Write(raw);
            Chunk("IDAT", ms.ToArray());
        }
        Chunk("IEND", Array.Empty<byte>());
    }

    static uint Crc(byte[] bytes)
    {
        uint c = 0xffffffff;
        foreach (var b in bytes)
        {
            c ^= b;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xedb88320 ^ (c >> 1) : c >> 1;
        }
        return c ^ 0xffffffff;
    }
}
