using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;

static partial class Program
{
    /// <summary>gradescan - every visual environment's tonemap method beside its grading cubes, counted.</summary>
    static void RunGradeScan(AssetDatabase db)
    {
        var counts = new Dictionary<string, (int Count, string First)>();
        foreach (var name in db.Ebx.Keys.Where(k => k[(k.LastIndexOf('/') + 1)..].StartsWith("ve_", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            EbxPartition p;
            try { p = db.GetPartition(name); } catch { continue; }
            if (p?.Root?.Type != "VisualEnvironmentBlueprint") continue;
            var tonemap = p.Objects.FirstOrDefault(o => o.Type == "TonemapComponentData");
            foreach (var c in p.Objects.Where(o => o.Type == "ColorCorrectionComponentData"))
            {
                var cubes = string.Join(" ", c.Fields.Where(f => f.Value is EbxPointer { External: { } }).Select(f => $"{f.Key}={db.ResolveFileGuid(((EbxPointer)f.Value).External.Value.FileGuid, "")}"));
                var key = $"method {tonemap?["TonemapMethod"] ?? "-"} hue {c["Hue"]} grading {c["ColorGradingEnable"]} {cubes}";
                counts[key] = counts.TryGetValue(key, out var had) ? (had.Count + 1, had.First) : (1, name);
            }
        }
        foreach (var (key, (count, first)) in counts.OrderByDescending(x => x.Value.Count)) Console.WriteLine($"{count,4} {key}  e.g. {first}");
    }
}
