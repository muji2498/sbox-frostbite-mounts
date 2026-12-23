using System;
using System.Linq;
using Frostbite;
using FrostbiteMounts.Bf4;
static partial class Program
{
    /// <summary>mvdbscan - per BF4 weapon mesh section, the Diffuse its mesh variation database gives (or "-": name matching).</summary>
    static void RunMvdbScan(AssetDatabase db)
    {
        foreach (var bp in Bf4WeaponInfo.FindBlueprints(db))
        {
            Bf4WeaponInfo w; try { w = Bf4WeaponInfo.Read(db, bp); } catch { continue; }
            if (w == null) continue;
            foreach (var mesh in new[] { w.Mesh1p, w.Mesh3p }.Concat(w.Parts1p.Select(p => p.Mesh)).Where(m => m != null).Distinct())
            {
                var lod = db.ReadMeshSet(db.Res[mesh]).Lods[0];
                var parts = lod.Sections.Where(s => !string.IsNullOrEmpty(s.MaterialName)).Select(s =>
                    $"{s.MaterialName}={(Frostbite.Fb2013.MeshVariationIndex.Of(db).Textures(mesh, s.MaterialId, "win32/weapons/", "gameplay/weapons/", "gameplay/gadgets/").TryGetValue("Diffuse", out var d) ? d.Split('/').Last() : "-")}");
                Console.WriteLine($"{w.Id,-12} {mesh.Split('/').Last(),-32} {string.Join("  ", parts)}");
            }
        }
    }
}
