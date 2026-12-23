using System;
using System.Linq;
using System.Collections.Generic;
using Frostbite;
using Frostbite.Dxbc;
using Frostbite.Fb2013;

static partial class Program
{
    /// <summary>sdbrun {res} {graph} - a graph's G-buffer passes (four targets, no lightmaps): signatures, slots.</summary>
    static void RunSdbRun(AssetDatabase db, string res, string graph)
    {
        var data = db.GetResData(db.Res[res]);
        var runs = ShaderDatabase.ShaderRuns(data, 0); var vruns = ShaderDatabase.ShaderRuns(data, 1);
        Console.WriteLine($"ps runs: {string.Join(", ", runs.Select(r => r.Count))} vs runs: {string.Join(", ", vruns.Select(r => r.Count))}");
        var seen = new HashSet<(int, long)>();
        foreach (var (d, s) in ShaderDatabase.SolutionsOf(data, ShaderDatabase.Hash(graph)))
        {
            long ps = BitConverter.ToInt64(data, s + 32), block = BitConverter.ToInt64(data, s + 72);
            if (d >= runs.Count || ps >= runs[d].Count || !seen.Add((d, ps))) continue;
            var sh = Sm4Shader.Read(data, runs[d][(int)ps]);
            if (sh is null) { Console.WriteLine($"db {d} ps {ps}: unreadable"); continue; }
            int targets = sh.Outputs.Count(o => o.Name == "SV_Target");
            bool lm = sh.Textures.Any(t => t.Name.Contains("lightMap"));
            Console.WriteLine($"db {d} ps {ps} block {block}: {sh.Instructions.Count} ins, {targets} targets, lightmap {lm}, uses {seen.Count}");
            if (targets != 4 || lm) continue;
            Console.WriteLine("   in: " + string.Join(" ", sh.Inputs.Select(i => $"v{i.Register}:{i.Name}{i.Index}/{i.Mask:X}")));
            long vsi = BitConverter.ToInt64(data, s + 24);
            var vs = vsi < vruns[d].Count ? Sm4Shader.Read(data, vruns[d][(int)vsi]) : null;
            if (vs != null) { Console.WriteLine($"   vs {vsi} in: " + string.Join(" ", vs.Inputs.Select(i => $"v{i.Register}:{i.Name}{i.Index}/{i.Mask:X}"))); Console.WriteLine("   vs out: " + string.Join(" ", vs.Outputs.Select(i => $"o{i.Register}:{i.Name}{i.Index}/{i.Mask:X}"))); Console.WriteLine($"   vs cbs/ins {vs.Instructions.Count}"); }
            Console.WriteLine("   cb: " + string.Join(" ", sh.Variables.Select(v => $"cb{v.Slot}@{v.Offset}:{v.Name}[{v.Size}]" + (v.Default is null ? "" : "=" + string.Join(",", v.Default)))));
            Console.WriteLine("   tex: " + string.Join(" ", sh.Textures.Select(t => $"t{t.Register}:{t.Name}")));
        }
    }
}
