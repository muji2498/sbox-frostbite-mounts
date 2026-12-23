using System;
using Frostbite;
static partial class Program
{
    /// <summary>mvtex {mesh} {databases} - each section's textures from the mesh variation databases under a folder.</summary>
    static void RunMvTex(AssetDatabase db, string mesh, string databases)
    {
        var ms = db.ReadMeshSet(db.Res[mesh]);
        foreach (var s in ms.Lods[0].Sections)
        {
            Console.WriteLine($"[{s.MaterialName}] material {s.MaterialId}");
            foreach (var (k, v) in Frostbite.Fb2013.MeshVariationIndex.Of(db).Textures(mesh, s.MaterialId, databases, ""))
                Console.WriteLine($"   {k,-24} {v} {(db.Res.TryGetValue(v, out var r) ? db.ReadTexture(r) is var t ? $"{t.FormatName} {t.Width}x{t.Height}" : "" : "no res")}");
        }
    }
}
