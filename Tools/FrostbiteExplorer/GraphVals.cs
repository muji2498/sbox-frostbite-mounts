using System;
using System.Linq;
using Frostbite;

static partial class Program
{
    /// <summary>graphvals {level} {mesh} - each of a mesh's materials' shader graph parameter defaults and textures.</summary>
    static void RunGraphVals(AssetDatabase db, string level, string mesh)
    {
        var sdb = Frostbite.Fb2013.LevelShaderDatabases.Of(db);
        sdb.Load(level + "/shaderdb");
        var ms = db.ReadMeshSet(db.Res[mesh]);
        foreach (var s in ms.Lods[0].Sections.DistinctBy(s => s.MaterialId))
        {
            Console.WriteLine($"[{s.MaterialId} {s.MaterialName}] textures: {string.Join(", ", sdb.GraphTextures(mesh, s.MaterialId))}");
            foreach (var (k, v) in sdb.GraphVectors(mesh, s.MaterialId)) Console.WriteLine($"    {k} = {v}");
        }
    }
}
