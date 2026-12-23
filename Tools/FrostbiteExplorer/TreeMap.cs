using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    static ushort Be16(byte[] d, int o) => (ushort)(d[o] << 8 | d[o + 1]);

    /// <summary>treemap {terrain} {block} [from hex] [count] - each block of a terrain tree as S (smooth big-endian u16s), F (one byte
    /// repeated) or . (other); then, at 'from', the row width that best lines the u16s up.</summary>
    static void RunTreeMap(AssetDatabase db, string terrainName, int block, int from, int count)
    {
        var tree = db.GetResData(db.ResByRid[(ulong)db.GetPartition(terrainName).Root["TerrainStreamingTreeResource"]]);
        var line = new System.Text.StringBuilder();
        int start = from > 0 ? from : 0, end = count > 0 ? Math.Min(tree.Length, start + count * block) : tree.Length;
        for (int o = start; o + block <= end; o += block)
        {
            double diff = 0; int n = 0;
            for (int k = o; k + 4 <= o + block; k += 2) { diff += Math.Abs(Be16(tree, k + 2) - Be16(tree, k)); n++; }
            bool fill = Enumerable.Range(o, block).All(k => tree[k] == tree[o]);
            line.Append(fill ? 'F' : diff / n < 600 ? 'S' : '.');
            if (line.Length == 128) { Console.WriteLine($"{o - 127 * block:X8} {line}"); line.Clear(); }
        }
        if (line.Length > 0) Console.WriteLine($"........ {line}");
    }

    /// <summary>treewidth {terrain} {hex offset} {bytes} - the row widths (in u16s) that best line up big-endian u16s there.</summary>
    static void RunTreeWidth(AssetDatabase db, string terrainName, int at, int bytes)
    {
        var tree = db.GetResData(db.ResByRid[(ulong)db.GetPartition(terrainName).Root["TerrainStreamingTreeResource"]]);
        var scores = Enumerable.Range(16, 300).Select(w =>
        {
            double d = 0; int n = 0;
            for (int k = at; k + 2 * w + 2 <= at + bytes; k += 2) { d += Math.Abs(Be16(tree, k + 2 * w) - Be16(tree, k)); n++; }
            return (w, d / Math.Max(n, 1));
        }).OrderBy(x => x.Item2).Take(8);
        double step = 0; int m = 0; for (int k = at; k + 4 <= at + bytes; k += 2) { step += Math.Abs(Be16(tree, k + 2) - Be16(tree, k)); m++; }
        Console.WriteLine($"neighbour diff {step / m:0.#}; best widths " + string.Join("  ", scores.Select(s => $"{s.w}:{s.Item2:0.#}")));
    }
}
