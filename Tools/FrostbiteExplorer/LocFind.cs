using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>locfind - ebx and res whose names mention localization/loc/strings.</summary>
    static void RunLocFind(AssetDatabase db)
    {
        foreach (var n in db.Ebx.Keys.Where(k => k.Contains("locali", StringComparison.OrdinalIgnoreCase) || k.Contains("stringtable", StringComparison.OrdinalIgnoreCase)).Take(30)) Console.WriteLine("ebx " + n);
        foreach (var r in db.Res.Values.Where(r => r.Name.Contains("locali", StringComparison.OrdinalIgnoreCase) || r.Name.EndsWith("/en", StringComparison.OrdinalIgnoreCase) || r.Name.Contains("/en/", StringComparison.OrdinalIgnoreCase)).Take(30)) Console.WriteLine($"res {r.Name} {r.ResType:X8}");
    }
}
