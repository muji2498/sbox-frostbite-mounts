using System;
using System.Linq;
using Frostbite;
using Frostbite.Levels;
static partial class Program
{
    /// <summary>paintscan {level} - the level's meshes whose materials name paint colours, with them.</summary>
    static void RunPaintScan(AssetDatabase db, string level)
    {
        var lr = LevelReader.Read(db, level);
        foreach (var mesh in lr.Meshes.Select(m => m.Mesh).Distinct())
        {
            Frostbite.Ebx.EbxPartition p; try { p = db.GetPartition(mesh); } catch { continue; }
            if (p?.Root is null) continue;
            foreach (var mat in p.Root.GetArray("Materials").Select(Frostbite.Ebx.EbxObject.From).Where(m => m is not null))
            {
                if (mat["Shader"] is not Frostbite.Ebx.EbxObject shader) continue;
                var vs = shader.GetArray("VectorParameters").Select(Frostbite.Ebx.EbxObject.From).Where(v => v?["ParameterName"] is string n && n.Contains("Paint", StringComparison.OrdinalIgnoreCase)).ToList();
                if (vs.Count == 0) continue;
                Console.WriteLine($"{mesh}: " + string.Join("; ", vs.Select(v => { var x = (Frostbite.Ebx.EbxObject)v["Value"]; return $"{v["ParameterName"]}=({x["x"]:0.##},{x["y"]:0.##},{x["z"]:0.##})"; })));
            }
        }
    }
}
static partial class Program
{
    /// <summary>graphvecs {mesh} - the shader graph parameter defaults of each of a mesh's materials.</summary>
    static void RunGraphVecs(AssetDatabase db, string mesh, string shaderdb = "levels/mp/mp_prison/mp_prison/shaderdb")
    {
        var sdb = Frostbite.Fb2013.LevelShaderDatabases.Of(db);
        sdb.Load(shaderdb);
        for (int i = 0; i < 4; i++)
        {
            var v = sdb.GraphVectors(mesh, i);
            Console.WriteLine($"material {i}: tex [{string.Join(", ", sdb.GraphTextures(mesh, i))}] " + string.Join("; ", v.Select(kv => $"{kv.Key}={kv.Value}")));
        }
    }
}
