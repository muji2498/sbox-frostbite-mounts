using System;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    /// <summary>ebxref {name} [prefix] - ebx partitions (under prefix, default gameplay/) importing the named one.</summary>
    static void RunEbxRef(AssetDatabase db, string name, string prefix)
    {
        var target = db.GetPartition(name)?.FileGuid;
        if (target == null) { Console.WriteLine("no such ebx"); return; }
        foreach (var k in db.Ebx.Keys.Where(k => k.StartsWith(prefix ?? "gameplay/", StringComparison.OrdinalIgnoreCase)).OrderBy(k => k))
        {
            EbxPartition p; try { p = db.GetPartition(k); } catch { continue; }
            if (p?.Imports.Any(i => i.FileGuid == target) == true) Console.WriteLine(k);
        }
    }
}
