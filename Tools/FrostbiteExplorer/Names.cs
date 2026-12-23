using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    static void RunNames(AssetDatabase db, string type, string contains)
    {
        var lib = AntLibrary.Load(db, null);
        foreach (var o in lib.Set.Objects.Where(o => (type == "*" || o.Type == type) && (o.Name ?? "").Contains(contains, StringComparison.OrdinalIgnoreCase)))
            Console.WriteLine($"{o.Type,-28} {o.Name} {Short(o.Guid)}");
    }
}