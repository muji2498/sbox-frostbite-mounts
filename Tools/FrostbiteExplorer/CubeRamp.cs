using System;
using System.Linq;
using Frostbite;

static partial class Program
{
    /// <summary>cuberamp {texture...} - colour cubes' greys along their diagonal, and the ramps of their red, green and blue edges.</summary>
    static void RunCubeRamp(AssetDatabase db, string[] names)
    {
        foreach (var name in names)
        {
            var header = db.ReadTexture(db.Res[name]);
            var data = db.GetChunkData(header.ChunkId);
            int n = header.Width;
            Console.WriteLine($"{name}: {header.Type} {header.Format} {n}x{header.Height}x{header.Depth}, {data.Length} bytes");
            int texel = data.Length / (n * n * n);
            if (texel is not (4 or 8)) continue;
            // An HDR grade's cube: ten bits a channel, its green running up the rows.
            bool hdr = header.Format == Frostbite.Resources.TexFormat.Unknown && texel == 4;
            string At(int x, int y, int z)
            {
                if (hdr) y = n - 1 - y;
                int o = ((z * n + y) * n + x) * texel;
                if (hdr)
                {
                    uint v = BitConverter.ToUInt32(data, o);
                    return $"{v & 1023}/{v >> 10 & 1023}/{v >> 20 & 1023}";
                }
                return string.Join("/", Enumerable.Range(0, 3).Select(c => texel == 8 ? ((float)BitConverter.ToHalf(data, o + c * 2)).ToString("0.###") : data[o + c].ToString()));
            }
            Console.WriteLine("  grey  " + string.Join(" ", Enumerable.Range(0, n).Select(i => At(i, i, i))));
            Console.WriteLine("  red   " + string.Join(" ", Enumerable.Range(0, n).Select(i => At(i, 0, 0))));
            Console.WriteLine("  green " + string.Join(" ", Enumerable.Range(0, n).Select(i => At(0, i, 0))));
            Console.WriteLine("  blue  " + string.Join(" ", Enumerable.Range(0, n).Select(i => At(0, 0, i))));
        }
    }
}
