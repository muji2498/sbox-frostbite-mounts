using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
static partial class Program
{
    // A SWBF2 tree tile as probed: box, then 6 bytes, then width x width big-endian u16 heights across its height range.
    record ProbeTile(float X, float Z, float Size, float Y0, float Y1, int Data);

    static List<ProbeTile> ProbeTiles(byte[] tree, int width)
    {
        float F(int o) => BitConverter.ToSingle(tree, o);
        var tiles = new List<ProbeTile>();
        for (int o = 0x88; o + 30 + width * width * 2 <= tree.Length; o += 2)
        {
            float x0 = F(o), y0 = F(o + 4), z0 = F(o + 8), x1 = F(o + 12), y1 = F(o + 16), z1 = F(o + 20), size = x1 - x0;
            if (!(size >= 16 && size <= 4096) || Math.Abs((z1 - z0) - size) > 0.01f || !(y1 >= y0) || Math.Abs(x0) > 20000 || Math.Abs(z0) > 20000 || Math.Abs(y0) > 20000) continue;
            if (Math.Abs(Math.Log2(size) - Math.Round(Math.Log2(size))) > 1e-6) continue;
            if (BitConverter.ToUInt32(tree, o + 24) != 0x00010000) continue;
            tiles.Add(new(x0, z0, (float)Math.Round(size), y0, y1, o + 30));
            o += 28 + width * width * 2;
        }
        return tiles;
    }

    /// <summary>treeborder {terrain} [width] - matches side by side tiles' shared edges for each sample offset.</summary>
    static void RunTreeBorder(AssetDatabase db, string terrainName, int width)
    {
        var tree = db.GetResData(db.ResByRid[(ulong)db.GetPartition(terrainName).Root["TerrainStreamingTreeResource"]]);
        var tiles = ProbeTiles(tree, width);
        Console.WriteLine($"{tiles.Count} tiles of {width}; sizes " + string.Join(" ", tiles.GroupBy(t => t.Size).OrderByDescending(g => g.Key).Select(g => $"{g.Key}:{g.Count()}")));
        float H(ProbeTile t, int col, int row) => Be16(tree, t.Data + (row * width + col) * 2) / 64f;
        var at = tiles.GroupBy(t => (t.X, t.Z, t.Size)).ToDictionary(g => g.Key, g => g.First());
        int cells = width - 9;
        for (int lead = 0; lead <= 9; lead++)
        {
            double err = 0; int n = 0;
            foreach (var a in tiles)
                if (at.TryGetValue((a.X + a.Size, a.Z, a.Size), out var b))
                    for (int row = 0; row < width; row += 4) { err += Math.Abs(H(a, lead + cells, row) - H(b, lead, row)); n++; }
            double errZ = 0; int nz = 0;
            foreach (var a in tiles)
                if (at.TryGetValue((a.X, a.Z + a.Size, a.Size), out var b))
                    for (int col = 0; col < width; col += 4) { errZ += Math.Abs(H(a, col, lead + cells) - H(b, col, lead)); nz++; }
            Console.WriteLine($"lead {lead}: x edge {err / Math.Max(n, 1):0.###} m over {n}, z edge (rows) {errZ / Math.Max(nz, 1):0.###} m over {nz}");
        }
    }
}
