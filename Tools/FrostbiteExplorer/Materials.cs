using System;
using System.Linq;
using Frostbite;
using Frostbite.Resources;
static partial class Program
{
    static void RunMaterials(AssetDatabase db, string name)
    {
        var res = db.Res[name];
        var ms = db.ReadMeshSet(res);
        db.Res.TryGetValue(name + "_mesh/blocks", out var dres);
        var depot = dres != null ? ShaderBlockDepot.Read(db.GetResData(dres), dres.ResMeta) : null;
        var map = db.TextureByInstanceGuid;
        var lod = ms.Lods[0];
        for (int i = 0; i < lod.Sections.Count; i++)
        {
            var s = lod.Sections[i];
            Console.WriteLine($"section {i} [{s.MaterialName}] material {s.MaterialId} prim {s.PrimitiveType} tris {s.PrimitiveCount}");
            if (depot == null) continue;
            foreach (var p in depot.GetTextureParams(0, i))
            {
                map.TryGetValue(p.TextureGuid, out var tn);
                string fmt = "";
                if (tn != null && db.Res.TryGetValue(tn, out var tr)) { var t = db.ReadTexture(tr); fmt = $"{t.FormatName} {t.Width}x{t.Height}"; }
                Console.WriteLine($"   {p.NameHash:X8} -> {tn ?? p.TextureGuid.ToString()} {fmt}");
            }
        }
    }
}
