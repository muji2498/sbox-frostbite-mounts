using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    static void RunSectionScan(AssetDatabase db, string key, int length)
    {
        var lib = AntLibrary.Load(db, null);
        var o = lib.Set.Objects.FirstOrDefault(x => Short(x.Guid) == key);
        Console.WriteLine($"{o.Type} {o.Name} at {o.DataOffset}");
        foreach (var (off, e) in lib.Set.ScanAfter(o, length))
            Console.WriteLine($"  +{off}: {e.Type} {e.Name} {(e.Guid != Guid.Empty ? Short(e.Guid) : "")} :: {Describe(lib, e).Substring(0, Math.Min(220, Describe(lib, e).Length))}");
    }
}
