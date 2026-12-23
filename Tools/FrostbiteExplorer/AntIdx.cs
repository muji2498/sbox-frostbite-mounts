using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    static void RunAntIdx(AssetDatabase db, string[] idx)
    {
        var lib = AntLibrary.Load(db, null);
        Console.WriteLine($"objects {lib.Set.Objects.Count}");
        foreach (var s in idx) { int i = int.Parse(s); var o = lib.Set.Objects[i]; Console.WriteLine($"[{i}] {o.Type} {o.Name} {Short(o.Guid)} :: {Describe(lib, o)}"); }
    }
}
