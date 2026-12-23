using System;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    /// <summary>fieldtypes {partition} {type...} - the stored type of each plain field of a partition's objects of those types (and those they embed).</summary>
    static void RunFieldTypes(AssetDatabase db, string name, string[] types)
    {
        var seen = new System.Collections.Generic.HashSet<string>();
        void Walk(EbxObject o, int depth)
        {
            if (o is null || depth > 4 || !seen.Add(o.Type)) return;
            Console.WriteLine($"{o.Type}: " + string.Join("  ", o.Fields.Where(f => f.Value is not (EbxObject or EbxPointer or System.Collections.Generic.List<object>)).Select(f => $"{f.Key}:{f.Value?.GetType().Name}")));
            foreach (var f in o.Fields) if (f.Value is EbxObject e) Walk(e, depth + 1); else if (f.Value is EbxPointer { Internal: { } i }) Walk(i, depth + 1);
        }
        foreach (var o in db.GetPartition(name).Objects.Where(o => types.Contains(o.Type))) Walk(o, 0);
    }
}
