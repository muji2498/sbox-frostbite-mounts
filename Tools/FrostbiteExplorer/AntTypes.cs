using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    static void RunAntTypes(AssetDatabase db, string filter)
    {
        var lib = AntLibrary.Load(db, null);
        foreach (var g in lib.Set.Objects.GroupBy(o => o.Type).Where(g => filter == "-" || g.Key.Contains(filter, StringComparison.OrdinalIgnoreCase)).OrderByDescending(g => g.Count()))
        {
            var t = lib.Set.TypesByHash.Values.FirstOrDefault(x => x.Name == g.Key);
            Console.WriteLine($"{g.Count(),6} {g.Key}  [{(t == null ? "" : string.Join(", ", t.Fields.Select(f => $"{f.Name}:{f.Type?.Name}")))}]");
        }
    }
}
