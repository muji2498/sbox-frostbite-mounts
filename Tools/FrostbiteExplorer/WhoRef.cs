using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    /// <summary>whoref {name} - every object referencing a named object, directly or through embedded data.</summary>
    static void RunWhoRef(AssetDatabase db, string name)
    {
        var lib = AntLibrary.Load(db, null);
        var targets = lib.Set.Objects.Where(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase)).Select(o => o.Guid).ToHashSet();
        Console.WriteLine($"{targets.Count} targets");
        foreach (var o in lib.Set.Objects)
        {
            if (RefsOf(o).Any(targets.Contains)) { Console.WriteLine($"direct {o.Type} {o.Name} {Short(o.Guid)}"); continue; }
            foreach (var k in o.Fields.Keys.Where(k => !k.StartsWith("__") && o.Fields[k] is long or object[]))
            {
                System.Collections.Generic.List<AntObject> emb; try { emb = lib.Set.Embedded(o, k); } catch { continue; }
                foreach (var e in emb) if (RefsOf(e).Any(targets.Contains)) Console.WriteLine($"embedded {o.Type} {o.Name} {Short(o.Guid)} .{k} -> {e.Type} {Describe(lib, e)}");
            }
        }
    }
}
