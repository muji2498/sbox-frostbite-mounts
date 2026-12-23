using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>typefind {prefix} {type} - first ebx under a prefix holding an object of a type, with that object's fields.</summary>
    static void RunTypeFind(AssetDatabase db, string prefix, string type)
    {
        foreach (var k in db.Ebx.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
        {
            Frostbite.Ebx.EbxPartition p; try { p = db.GetPartition(k); } catch { continue; }
            var o = p.Objects.FirstOrDefault(x => x.Type == type);
            if (o == null) continue;
            Console.WriteLine(k);
            foreach (var f in o.Fields) Console.WriteLine($"  {f.Key} = {(f.Value is System.Collections.Generic.List<object> l ? $"list[{l.Count}] first {l.FirstOrDefault()}" : f.Value)}");
            return;
        }
    }
}
