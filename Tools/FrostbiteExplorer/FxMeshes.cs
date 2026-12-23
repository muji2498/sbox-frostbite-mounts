using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>fxmeshes - meshes outside fx/ drawn only by fx/ shaders (left out of levels: see LevelReader.DrawnAsEffect).</summary>
    static void RunFxMeshes(AssetDatabase db)
    {
        foreach (var name in db.Res.Keys.Where(k => k.EndsWith("_mesh", StringComparison.OrdinalIgnoreCase) && !k.StartsWith("fx/", StringComparison.OrdinalIgnoreCase) && !k.Contains("/fx/", StringComparison.OrdinalIgnoreCase) && db.Ebx.ContainsKey(k)).OrderBy(k => k))
        {
            string[] g; try { g = Frostbite.Resources.GlassShaders.GraphsOf(db, name); } catch { continue; }
            if (g.Length > 0 && g.All(x => x is not null && x.StartsWith("fx/", StringComparison.OrdinalIgnoreCase)))
                Console.WriteLine($"{name}  [{string.Join(", ", g.Distinct().Select(x => x))}]");
        }
    }
}
