using System;
using System.Linq;
using Frostbite.Dxbc;
using Frostbite;
using Frostbite.Fb2013;
using Frostbite.Resources;

static partial class Program
{
    /// <summary>meshrecipe {level} {mesh} - the recipe each of a mesh's materials gets, traced.</summary>
    static void RunMeshRecipe(AssetDatabase db, string level, string mesh)
    {
        var sdb = LevelShaderDatabases.Of(db);
        sdb.Load(level + "/shaderdb");
        SurfaceTexture Info(string name)
        {
            if (!db.Res.TryGetValue(name, out var r)) return null;
            var h = db.ReadTexture(r);
            return TextureDecoder.Stats(h, db.GetChunkData(h.ChunkId)) is { } s ? new SurfaceTexture(s.Mean, s.Deviation, h.IsSrgb) : null;
        }
        ShaderRecipe.Trace = Console.WriteLine;
        var ms = db.ReadMeshSet(db.Res[mesh]);
        foreach (var s in ms.Lods[0].Sections.DistinctBy(s => s.MaterialId))
        {
            Console.WriteLine($"== [{s.MaterialId} {s.MaterialName}] graph {sdb.GraphPass(mesh, s.MaterialId)?.Graph:X8}");
            if (sdb.GraphPass(mesh, s.MaterialId) is not { } found) { Console.WriteLine("   no pass"); continue; }
            var r = ShaderRecipe.Probe(found.Pass, Info, sdb.GraphVectors(mesh, s.MaterialId), out var why);
            Console.WriteLine($"   {why}\n   {r?.ToString() ?? "-"}");
            if (sdb.GraphEmission(mesh, s.MaterialId) is { } glow)
            {
                var made = ShaderRecipe.ProbeEmission(glow.Pass, Info, null, out var glowWhy);
                var at = ShaderRecipe.EmissionAt(glow.Pass, sdb.GraphVectors(mesh, s.MaterialId));
                Console.WriteLine($"   glow: {glowWhy} {made?.ToString() ?? "-"}; scale at its values {at?.ToString() ?? "-"}");
                if (Environment.GetEnvironmentVariable("DUMP_GLOW") == "1")
                {
                    Console.WriteLine("   textures: " + string.Join(", ", glow.Pass.Textures.Select(t => $"t{t.Key} {t.Value}")));
                    Console.WriteLine("   vectors: " + string.Join(", ", glow.Pass.Vectors.Select(v => $"{v.Key}={v.Value}")));
                    Console.WriteLine("   material: " + string.Join(", ", sdb.GraphVectors(mesh, s.MaterialId)?.Select(v => $"{v.Key}={v.Value}") ?? []));
                    Console.WriteLine(Disassemble(glow.Pass.Code, 0)?.Replace("\0", ""));
                }
            }
        }
    }
}
