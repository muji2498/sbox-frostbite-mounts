using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    /// <summary>listed {partition} {type} - where a partition's objects of a type are listed: its root's Objects, a nested
    /// blueprint's, another object's field, or nowhere.</summary>
    static void RunListed(AssetDatabase db, string name, string type)
    {
        var p = db.GetPartition(name);
        var wanted = p.Objects.Where(o => o.Type == type).ToHashSet();
        var where = new Dictionary<string, int>();
        foreach (var o in p.Objects)
            foreach (var (field, value) in Fields(o))
                foreach (var v in Flatten(value))
                    if (v is EbxPointer { Internal: { } i } && wanted.Contains(i))
                    {
                        var key = $"{o.Type}.{field}";
                        where[key] = (where.TryGetValue(key, out var c) ? c : 0) + 1;
                    }
        Console.WriteLine($"{wanted.Count} {type}");
        foreach (var kv in where.OrderByDescending(k => k.Value)) Console.WriteLine($"  {kv.Value,5} listed by {kv.Key}");
        static IEnumerable<(string, object)> Fields(EbxObject o) => o.Fields.Select(f => (f.Key, f.Value));
        static IEnumerable<object> Flatten(object v)
        {
            if (v is List<object> list) foreach (var x in list) foreach (var y in Flatten(x)) yield return y;
            else if (v is EbxObject e && e.InstanceGuid == Guid.Empty) foreach (var (_, f) in Fields(e)) foreach (var y in Flatten(f)) yield return y;
            else yield return v;
        }
    }
}
