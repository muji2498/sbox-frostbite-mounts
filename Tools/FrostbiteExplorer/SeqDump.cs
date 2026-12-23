using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    /// <summary>seqdump {name|#id} - follow guid refs and embedded DataRefs (Tracks...) down from an object, a few levels.</summary>
    static void RunSeqDump(AssetDatabase db, string key, int depth)
    {
        var lib = AntLibrary.Load(db, null);
        var o = key.StartsWith("#") ? lib.Set.Objects.FirstOrDefault(x => Short(x.Guid) == key) : lib.Set.Objects.FirstOrDefault(x => string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase));
        if (o == null) { Console.WriteLine("not found"); return; }
        Walk(lib, o, "", depth, new HashSet<Guid>());
    }

    static void Walk(AntLibrary lib, AntObject o, string indent, int depth, HashSet<Guid> seen)
    {
        Console.WriteLine($"{indent}{o.Type} {o.Name} {(o.Guid != Guid.Empty ? Short(o.Guid) : "(embedded)")}");
        if (o.Guid != Guid.Empty && !seen.Add(o.Guid)) { Console.WriteLine($"{indent}  (seen)"); return; }
        foreach (var kv in o.Fields.Where(kv => !kv.Key.StartsWith("__")))
        {
            bool dataRef = kv.Value is long || kv.Value is object[] arr && arr.Length > 0 && arr.All(x => x is long);
            if (dataRef && depth > 0)
            {
                var emb = lib.Set.Embedded(o, kv.Key);
                Console.WriteLine($"{indent}  {kv.Key} = DataRef x{emb.Count} raw {Describe(lib, kv.Value)}");
                foreach (var e in emb.Take(20)) Walk(lib, e, indent + "    ", depth - 1, seen);
                continue;
            }
            Console.WriteLine($"{indent}  {kv.Key} = {Describe(lib, kv.Value)}");
            if (depth > 0)
                foreach (var g in RefsOf(kv.Value).Distinct().Take(8))
                    if (lib.Set.ByGuid.GetValueOrDefault(g) is { } child && child.Type is not ("EnumerationAsset" or "LayoutHierarchyAsset" or "ChannelToDofAsset" or "GameStateEnumerationAsset"))
                        Walk(lib, child, indent + "    ", depth - 1, seen);
        }
    }
}
