using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;

static partial class Program
{
    static readonly int[,] XasCoefs = { { 0, 0 }, { 240, 0 }, { 460, -208 }, { 392, -220 } };

    /// <summary>Decode one 76-byte frame (128 samples) with a layout guess; returns samples.</summary>
    static short[] XasFrame(byte[] d, int f, bool rowInterleaved, bool highFirst)
    {
        var outp = new short[128];
        for (int i = 0; i < 4; i++)
        {
            uint v = BitConverter.ToUInt32(d, f + i * 4);
            int h2 = (short)(v & 0xFFF0), h1 = (short)((v >> 16) & 0xFFF0);
            int coef = (int)(v & 0x0F) & 3, shift = (int)((v >> 16) & 0x0F);
            outp[i * 32] = (short)h2; outp[i * 32 + 1] = (short)h1;
            for (int j = 0; j < 15; j++)
            {
                byte b = rowInterleaved ? d[f + 16 + j * 4 + i] : d[f + 16 + i * 15 + j];
                for (int k = 0; k < 2; k++)
                {
                    int nib = (highFirst ? (k == 0 ? b >> 4 : b) : (k == 0 ? b : b >> 4)) & 0xF;
                    if (nib >= 8) nib -= 16;
                    int s = ((nib << 12) >> shift) + ((XasCoefs[coef, 0] * h1 + XasCoefs[coef, 1] * h2 + 128) >> 8);
                    s = Math.Clamp(s, -32768, 32767);
                    outp[i * 32 + 2 + j * 2 + k] = (short)s;
                    h2 = h1; h1 = s;
                }
            }
        }
        return outp;
    }

    /// <summary>xastry {wave} - score the layout guesses by jumps at sub-frame joins and sample-to-sample roughness.</summary>
    static void RunXasTry(AssetDatabase db, string wave)
    {
        var root = db.GetPartition(wave).Root;
        var chunk = (Guid)root.GetArray("Chunks").OfType<Frostbite.Ebx.EbxObject>().First()["ChunkId"];
        var data = db.GetChunkData(chunk);
        int pos = 12; // first block
        int size = data[pos + 1] << 16 | data[pos + 2] << 8 | data[pos + 3];
        int frames = (size - 8) / 76;
        foreach (int step in new[] { 1, 2 })
        {
            double j = 0; int n = 0;
            for (int f = 0; f + step < frames / 2; f++)
            {
                var a = XasFrame(data, pos + 8 + f * 76, true, true);
                var b = XasFrame(data, pos + 8 + (f + step) * 76, true, true);
                j += Math.Abs(b[0] - 2.0 * a[127] + a[126]); n++;
            }
            Console.WriteLine($"frame step {step}: join {j / n:0}");
        }
        foreach (var row in new[] { true })
            foreach (var hi in new[] { true, false })
            {
                double join = 0, rough = 0; int nj = 0, nr = 0;
                for (int f = 0; f < Math.Min(frames / 2, 40); f++)
                {
                    var s = XasFrame(data, pos + 8 + f * 76, row, hi);
                    for (int i = 2; i < 128; i++) { double e = s[i] - 2.0 * s[i - 1] + s[i - 2]; if (i % 32 == 0) { join += Math.Abs(e); nj++; } else if (i % 32 > 3) { rough += e * e; nr++; } }
                }
                int match = 0, total = 0;
                for (int f = 0; f < frames / 2; f++)
                {
                    var s = XasFrame(data, pos + 8 + f * 76, row, hi);
                    for (int i = 0; i < 4; i++)
                    {
                        int header = (int)(BitConverter.ToUInt32(data, pos + 8 + f * 76 + i * 4) & 3);
                        int best = 0; double bestErr = double.MaxValue;
                        for (int c = 0; c < 4; c++)
                        {
                            double err = 0;
                            for (int k = i * 32 + 2; k < i * 32 + 32; k++) { double p = (XasCoefs[c, 0] * s[k - 1] + XasCoefs[c, 1] * s[k - 2]) / 256.0; err += (s[k] - p) * (s[k] - p); }
                            if (err < bestErr) { bestErr = err; best = c; }
                        }
                        if (best == header) match++;
                        total++;
                    }
                }
                Console.WriteLine($"row {row,-5} highFirst {hi,-5}: coef matches {match}/{total}");
                Console.WriteLine($"row {row,-5} highFirst {hi,-5}: join {join / nj,8:0} rough2 {Math.Sqrt(rough / nr),8:0}");
            }
    }
}
