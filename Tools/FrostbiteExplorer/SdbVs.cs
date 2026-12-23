using System;
using System.Linq;
using Frostbite;
using Frostbite.Fb2013;

static partial class Program
{
    /// <summary>sdbvs {shaderdb res} {graph} [max] - each distinct vertex shader of a graph's solutions.</summary>
    static void RunSdbVs(AssetDatabase db, string res, string graph, int max)
    {
        var data = db.GetResData(db.Res[res]);
        var blobs = new System.Collections.Generic.List<int>();
        for (int at = 0; ; at++) { int h = data.AsSpan(at).IndexOf("DXBC"u8); if (h < 0) break; at += h; blobs.Add(at); }
        var stages = blobs.Select(b => StageOf(data, b)).ToList();
        var starts = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<int>>();
        for (int i = 0; i < blobs.Count; i++)
            if (i == 0 || stages[i - 1] != stages[i]) { if (!starts.TryGetValue(stages[i], out var l)) starts[stages[i]] = l = new(); l.Add(i); }
        Console.WriteLine("runs: " + string.Join(", ", starts.Select(k => $"{k.Key} x{k.Value.Count}")));
        var seen = new System.Collections.Generic.HashSet<string>();
        bool first = true;
        foreach (var (d, s) in ShaderDatabase.SolutionsOf(data, ShaderDatabase.Hash(graph)))
        {
            if (first)
            {
                Console.WriteLine("solution words: " + string.Join(" ", Enumerable.Range(0, 14).Select(k => BitConverter.ToInt64(data, s + k * 8).ToString())));
                first = false;
            }
            for (int k = 0; k < 12; k++)
            {
                long idx = BitConverter.ToInt64(data, s + k * 8);
                if (idx < 0 || idx > 100000 || !starts.TryGetValue("vs", out var vsStarts) || d >= vsStarts.Count) continue;
                int b = vsStarts[d] + (int)idx;
                if (b >= blobs.Count || stages[b] != "vs") continue;
                var text = Disassemble(data, blobs[b])?.Replace("\0", "") ?? "";
                if (!text.Contains("vs_")) continue;
                var code = string.Join("\n", text.Split('\n').Where(l => l.Trim().Length > 0 && (!l.StartsWith("//") || l.Contains("TEXCOORD") || l.Contains("COLOR") || l.Contains("float") || l.Contains("POSITION") || l.Contains("BLEND"))));
                if (!seen.Add(code)) continue;
                Console.WriteLine($"==== db {d} solution @{s:X} field {k} vs {idx}");
                Console.WriteLine(code);
                if (seen.Count >= max) return;
            }
        }
    }
}
