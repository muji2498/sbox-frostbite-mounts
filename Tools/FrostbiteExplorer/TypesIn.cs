using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>typesin {prefix} [type filter] - every object type in the ebx under a prefix, counted, with the files holding those that match the filter.</summary>
    static void RunTypesIn(AssetDatabase db, string prefix, string filter)
    {
        var counts = new Dictionary<string, int>();
        var files = new Dictionary<string, HashSet<string>>();
        foreach (var name in db.Ebx.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
        {
            Frostbite.Ebx.EbxPartition p;
            try { p = db.GetPartition(name); } catch { continue; }
            if (p == null) continue;
            foreach (var o in p.Objects)
            {
                counts[o.Type] = (counts.TryGetValue(o.Type, out var c) ? c : 0) + 1;
                if (filter != null && o.Type.Contains(filter, StringComparison.OrdinalIgnoreCase))
                    (files.TryGetValue(o.Type, out var f) ? f : files[o.Type] = new()).Add(name);
            }
        }
        foreach (var kv in counts.Where(k => filter == null || k.Key.Contains(filter, StringComparison.OrdinalIgnoreCase)).OrderByDescending(k => k.Value))
            Console.WriteLine($"{kv.Value,6} {kv.Key}{(files.TryGetValue(kv.Key, out var f) ? "  in " + string.Join(", ", f.Take(6)) : "")}");
    }
}
