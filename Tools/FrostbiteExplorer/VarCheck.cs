using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>varcheck {mesh} {databases} [prefix...] - the mesh variation textures of each of the mesh's materials.</summary>
    static void RunVarCheck(AssetDatabase db, string[] a)
    {
        var mesh = db.GetPartition(a[1]);
        int n = mesh?.Root?.GetArray("Materials")?.Count ?? 0;
        Console.WriteLine($"{a[1]}: {n} materials; variation dbs: {string.Join(", ", db.Ebx.Keys.Where(k => k.Contains("meshvariationdb", StringComparison.OrdinalIgnoreCase) && k.Contains("weapon", StringComparison.OrdinalIgnoreCase)).Take(20))}");
        for (int i = 0; i < n; i++)
        {
            var t = Frostbite.Fb2013.MeshVariationIndex.Of(db).Textures(a[1], i, a[2], a.Skip(3).ToArray());
            Console.WriteLine($" {i}: {string.Join("; ", t.Select(kv => kv.Key + "=" + kv.Value))}");
        }
    }
}
