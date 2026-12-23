using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>treerange {terrain} - each probed tile's box beside its samples' min and max, read big- and little-endian.</summary>
    static void RunTreeRange(AssetDatabase db, string terrainName)
    {
        var tree = db.GetResData(db.ResByRid[(ulong)db.GetPartition(terrainName).Root["TerrainStreamingTreeResource"]]);
        foreach (var t in ProbeTiles(tree, 137).Take(10))
        {
            var be = Enumerable.Range(0, 137 * 137).Select(i => (int)Be16(tree, t.Data + i * 2)).ToList();
            var le = Enumerable.Range(0, 137 * 137).Select(i => (int)BitConverter.ToUInt16(tree, t.Data + i * 2)).ToList();
            Console.WriteLine($"{t.Size,5} at {t.X},{t.Z} y {t.Y0:0.##}..{t.Y1:0.##}: be {be.Min()}..{be.Max()} le {le.Min()}..{le.Max()}  be low nibbles {string.Join("", be.Take(4000).Select(v => v & 15).Distinct().OrderBy(v => v))}");
        }
    }
}
