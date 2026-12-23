using System;
using System.Linq;
using Frostbite;

static partial class Program
{
    /// <summary>resfind {substring} - res and ebx assets whose name holds it: res type and size.</summary>
    static void RunResFind(AssetDatabase db, string part)
    {
        foreach (var r in db.Res.Values.Where(r => r.Name.Contains(part, StringComparison.OrdinalIgnoreCase)).OrderBy(r => r.Name).Take(4000))
            Console.WriteLine($"res {r.ResType:X8} {r.OriginalSize,10} {r.Name}");
        foreach (var e in db.Ebx.Keys.Where(n => n.Contains(part, StringComparison.OrdinalIgnoreCase)).OrderBy(n => n).Take(40))
            Console.WriteLine($"ebx {e}");
    }
}
