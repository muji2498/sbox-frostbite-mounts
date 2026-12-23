using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>treebytes {terrain} {hex offset} {hex length} [u16] - a terrain streaming tree's bytes as hex words or u16s.</summary>
    static void RunTreeBytes(AssetDatabase db, string terrainName, int start, int length, bool u16)
    {
        var tree = db.GetResData(db.ResByRid[(ulong)db.GetPartition(terrainName).Root["TerrainStreamingTreeResource"]]);
        for (int o = start; o < Math.Min(tree.Length, start + length); o += 32)
            Console.WriteLine($"{o:X8}: " + (u16
                ? string.Join(" ", Enumerable.Range(0, 16).Where(k => o + k * 2 + 2 <= tree.Length).Select(k => BitConverter.ToUInt16(tree, o + k * 2).ToString().PadLeft(5)))
                : string.Join(" ", Enumerable.Range(0, 8).Where(k => o + k * 4 + 4 <= tree.Length).Select(k => BitConverter.ToUInt32(tree, o + k * 4).ToString("X8")))));
    }
}
