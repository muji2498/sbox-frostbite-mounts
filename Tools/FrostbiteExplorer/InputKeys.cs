using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    /// <summary>inputkeys {prefix} [id] - the input maps under a prefix: each concept's keys and pad buttons, and the concept each entry action is mapped from; only those with the id if given.</summary>
    static void RunInputKeys(AssetDatabase db, string prefix, string only)
    {
        int? id = only is null ? null : int.Parse(only, CultureInfo.InvariantCulture);
        foreach (var name in db.Ebx.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).OrderBy(k => k))
        {
            EbxPartition p; try { p = db.GetPartition(name); } catch { continue; }
            if (p?.Root is null) continue;
            var seen = new HashSet<EbxObject>();
            void Walk(object v, string path)
            {
                if (v is List<object> list) { for (int i = 0; i < list.Count; i++) Walk(list[i], $"{path}[{i}]"); return; }
                if (v is EbxPointer { Internal: null } || EbxObject.From(v) is not { } o || !seen.Add(o)) return;
                var ints = o.Fields.Where(f => f.Value is int).ToList();
                bool concept = o.Fields.ContainsKey("ConceptIdentifier");
                if (id is null ? concept : ints.Any(f => (int)f.Value == id))
                {
                    var inputs = o.GetArray("InputActions").Select(EbxObject.From).Where(a => a is not null)
                        .Select(a => a.Fields.ContainsKey("Key") ? $"key {a["Key"]}" : $"{a.Type} button {a["Button"]} axis {a["Axis"]}");
                    Console.WriteLine($"{name} {path} {o.Type} {o["NameSid"]} {string.Join(" ", ints.Select(f => $"{f.Key}={f.Value}"))} | {string.Join(", ", inputs)}");
                }
                foreach (var f in o.Fields) Walk(f.Value, $"{path}.{f.Key}");
            }
            foreach (var o in p.Objects) Walk(o, "");
        }
    }
}
