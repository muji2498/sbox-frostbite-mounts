using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>bundleof {name...} - the bundle each ebx is read from.</summary>
    static void RunBundleOf(AssetDatabase db, string[] names)
    {
        foreach (var n in names)
            Console.WriteLine(db.Ebx.TryGetValue(n, out var e) ? $"{n} -> {(e.BundleIndex >= 0 && e.BundleIndex < db.Bundles.Count ? db.Bundles[e.BundleIndex] : e.BundleIndex.ToString())}" : $"{n} -> (none)");
    }
}
