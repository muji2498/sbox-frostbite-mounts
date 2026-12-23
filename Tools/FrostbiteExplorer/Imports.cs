using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>imports {name} - the files a partition imports, named.</summary>
    static void RunImports(AssetDatabase db, string name)
    {
        var p = db.GetPartition(name);
        foreach (var g in p.Imports.GroupBy(i => i.FileGuid))
            Console.WriteLine($"{g.Key} {db.ResolveFileGuid(g.Key, "") ?? "?"} x{g.Count()}");
    }
}

static partial class Program
{
    /// <summary>importers {name} [prefix...] - the partitions (under the prefixes, if given) that import a named one.</summary>
    static void RunImporters(AssetDatabase db, string[] args)
    {
        var target = db.GetPartition(args[0]).FileGuid;
        var prefixes = args.Skip(1).ToArray();
        foreach (var key in db.Ebx.Keys.Where(k => prefixes.Length == 0 || prefixes.Any(p => k.StartsWith(p, StringComparison.OrdinalIgnoreCase))).ToList())
        {
            try { if (db.GetPartition(key).Imports.Any(i => i.FileGuid == target)) Console.WriteLine(key); }
            catch { }
        }
    }
}
