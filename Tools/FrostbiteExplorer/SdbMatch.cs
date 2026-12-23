using System;
using System.Linq;
using System.Collections.Generic;
using Frostbite;
using Frostbite.Fb2013;

static partial class Program
{
    /// <summary>A DXBC blob's texture bindings from its RDEF: (bind point, dimension, name).</summary>
    static List<(int Slot, int Dim, string Name)> RdefTextures(byte[] data, int at)
    {
        var r = new List<(int, int, string)>();
        int chunks = BitConverter.ToInt32(data, at + 28);
        for (int c = 0; c < chunks; c++)
        {
            int co = at + BitConverter.ToInt32(data, at + 32 + c * 4);
            if (BitConverter.ToUInt32(data, co) != 0x46454452) continue; // RDEF
            int b = co + 8;
            int n = BitConverter.ToInt32(data, b + 8), off = BitConverter.ToInt32(data, b + 12);
            for (int i = 0; i < n; i++)
            {
                int e = b + off + i * 32;
                if (BitConverter.ToInt32(data, e + 4) != 2) continue; // texture
                int no = b + BitConverter.ToInt32(data, e);
                int end = Array.IndexOf(data, (byte)0, no);
                r.Add((BitConverter.ToInt32(data, e + 20), BitConverter.ToInt32(data, e + 12), System.Text.Encoding.ASCII.GetString(data, no, end - no)));
            }
        }
        return r;
    }

    /// <summary>sdbmatch {res} {graph} - for each solution, the pixel shaders whose texture slots fit its block's registers.</summary>
    static void RunSdbMatch(AssetDatabase db, string res, string graph)
    {
        var data = db.GetResData(db.Res[res]);
        var blobs = new List<int>();
        for (int at = 0; ; at++) { int h = data.AsSpan(at).IndexOf("DXBC"u8); if (h < 0) break; at += h; blobs.Add(at); }
        var runs = new List<List<int>>();
        for (int i = 0; i < blobs.Count; i++) if (StageOf(data, blobs[i]) == "ps") { if (i == 0 || StageOf(data, blobs[i - 1]) != "ps") runs.Add(new()); runs[^1].Add(blobs[i]); }
        var tex = runs.Select(run => run.Select(b => RdefTextures(data, b)).ToList()).ToList();
        foreach (var (d, s) in ShaderDatabase.SolutionsOf(data, ShaderDatabase.Hash(graph)))
        {
            long ps = BitConverter.ToInt64(data, s + 32), block = BitConverter.ToInt64(data, s + 72);
            var regs = ShaderDatabase.BlockTextureRegisters(data, d, (int)block);
            var want = regs.Select(x => (int)(x.Register & 0xFF)).ToHashSet();
            var mine = ps < tex[d].Count ? tex[d][(int)ps] : new();
            Console.WriteLine($"sol @{s:X} first {BitConverter.ToUInt32(data, s):X8} ps {ps} +24 {BitConverter.ToInt64(data, s + 24)} block {block}: regs [{string.Join(",", regs.Select(x => x.Register))}]  ps slots [{string.Join(",", mine.Select(m => $"t{m.Slot}{(m.Dim == 9 ? "c" : "")}:{m.Name}"))}]");
            var fits = Enumerable.Range(0, tex[d].Count).Where(i => tex[d][i].Count > 0 && tex[d][i].Where(m => !m.Name.StartsWith("lightMap")).All(m => want.Contains(m.Slot))).ToList();
            Console.WriteLine($"   fitting ps: {fits.Count} e.g. {string.Join(" ", fits.Take(12))}");
        }
    }
}
