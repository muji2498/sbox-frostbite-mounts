using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    // Every object type inside the UI assets of the given root types, with how often each field is set.
    static void RunUiSurvey(AssetDatabase db, string rootTypes)
    {
        var roots = rootTypes.Split(',').ToHashSet();
        var counts = new Dictionary<string, int>();
        var fields = new Dictionary<string, Dictionary<string, string>>();
        void Visit(EbxObject o, HashSet<EbxObject> seen)
        {
            if (o is null || !seen.Add(o)) return;
            counts[o.Type] = counts.GetValueOrDefault(o.Type) + 1;
            if (!fields.TryGetValue(o.Type, out var f)) fields[o.Type] = f = new();
            foreach (var (k, v) in o.Fields)
            {
                f.TryAdd(k, v switch { EbxObject s => s.Type, EbxPointer => "ptr", List<object> l => "list", null => "null", _ => v.GetType().Name });
                Walk(v, seen);
            }
        }
        void Walk(object v, HashSet<EbxObject> seen)
        {
            switch (v)
            {
                case EbxObject s: Visit(s, seen); break;
                case EbxPointer { Internal: { } i }: Visit(i, seen); break;
                case List<object> l: foreach (var x in l) Walk(x, seen); break;
            }
        }
        int files = 0;
        foreach (var e in EbxIndex(db).Where(e => roots.Contains(e.Type)))
        {
            try { var part = db.GetPartition(e.Name); var seen = new HashSet<EbxObject>(ReferenceEqualityComparer.Instance); foreach (var o in part.Objects) Visit(o, seen); files++; }
            catch (Exception ex) { Console.WriteLine($"FAIL {e.Name}: {ex.Message}"); }
        }
        Console.WriteLine($"{files} files");
        foreach (var (t, n) in counts.OrderByDescending(x => x.Value))
            Console.WriteLine($"{n,7} {t}: {string.Join(", ", fields[t].Select(kv => $"{kv.Key}:{kv.Value}"))}");
    }
}
