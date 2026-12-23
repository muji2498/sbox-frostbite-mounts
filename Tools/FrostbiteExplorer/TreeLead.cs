using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>treelead {terrain} - for each leading border, how many tiles' boxes give exactly the height range of the 129 x 129
    /// samples it leaves.</summary>
    static void RunTreeLead(AssetDatabase db, string terrainName)
    {
        var tree = db.GetResData(db.ResByRid[(ulong)db.GetPartition(terrainName).Root["TerrainStreamingTreeResource"]]);
        var tiles = ProbeTiles(tree, 137);
        for (int lead = 0; lead <= 8; lead++)
        {
            int exact = 0; double err = 0;
            foreach (var t in tiles)
            {
                float lo = float.MaxValue, hi = float.MinValue;
                for (int r = lead; r <= lead + 128; r++) for (int c = lead; c <= lead + 128; c++) { float h = Be16(tree, t.Data + (r * 137 + c) * 2) / 64f; lo = Math.Min(lo, h); hi = Math.Max(hi, h); }
                double e = Math.Abs(lo - t.Y0) + Math.Abs(hi - t.Y1); err += e; if (e < 0.02) exact++;
            }
            Console.WriteLine($"lead {lead}: {exact}/{tiles.Count} exact, mean error {err / tiles.Count:0.###} m");
        }
    }
}
