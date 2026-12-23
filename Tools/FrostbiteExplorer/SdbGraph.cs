using System;
using System.Linq;
using Frostbite;
using Frostbite.Fb2013;

static partial class Program
{
    static uint CaseHash(string s) { uint h = 5381; foreach (var c in s) h = (h * 33) ^ c; return h; }

    /// <summary>sdbgraph {shaderdb res} {graph} [max] - each distinct pixel shader of a graph's solutions: its texture bindings (from
    /// the solution's parameter block, by register) and its code.</summary>
    static void RunSdbGraph(AssetDatabase db, string res, string graph, int max)
    {
        var data = db.GetResData(db.Res[res]);
        var blobs = new System.Collections.Generic.List<int>();
        for (int at = 0; ; at++) { int h = data.AsSpan(at).IndexOf("DXBC"u8); if (h < 0) break; at += h; blobs.Add(at); }
        // each database's pixel shaders: the runs of ps blobs, in order
        var psStarts = new System.Collections.Generic.List<int>();
        for (int i = 0; i < blobs.Count; i++) if (StageOf(data, blobs[i]) == "ps" && (i == 0 || StageOf(data, blobs[i - 1]) != "ps")) psStarts.Add(i);
        var seen = new System.Collections.Generic.HashSet<string>();
        foreach (var (d, s) in ShaderDatabase.SolutionsOf(data, ShaderDatabase.Hash(graph)))
        {
            long ps = BitConverter.ToInt64(data, s + 32);
            long block = BitConverter.ToInt64(data, s + 72);
            if (d >= psStarts.Count) continue;
            var text = Disassemble(data, blobs[psStarts[d] + (int)ps]) ?? "(failed)";
            text = text.Replace("\0", "");
            var code = string.Join("\n", text.Split('\n').Where(l => !l.StartsWith("//") && l.Trim().Length > 0));
            var bind = string.Join("\n", text.Split('\n').Where(l => l.StartsWith("// texture_") || l.StartsWith("// sampler")));
            if (!seen.Add(code)) continue;
            Console.WriteLine($"==== db {d} solution @{s:X} ps {ps} block {block}");
            Console.WriteLine(string.Join("\n", ShaderDatabase.BlockTextureRegisters(data, d, (int)block).Select(x => $"   reg {x.Register}: {x.Name} hash {x.Hash:X8}")));
            Console.WriteLine(bind);
            foreach (var l in bind.Split('\n'))
            {
                var nm = l.Length > 3 ? l[3..].Split(' ')[0] : "";
                if (nm.StartsWith("texture_")) foreach (var cand in new[] { nm, nm[8..], nm.ToLowerInvariant(), nm[8..].ToLowerInvariant() }) Console.WriteLine($"      {cand} -> {ShaderDatabase.Hash(cand):X8} / case {CaseHash(cand):X8}");
            }
            Console.WriteLine(code);
            if (seen.Count >= max) break;
        }
    }
}
