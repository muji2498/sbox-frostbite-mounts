using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using FrostbiteMounts.Bf4;

static partial class Program
{
    /// <summary>Every weapon's 1p receiver and default parts, with their section names: where the sight glass is.</summary>
    static void RunLensScan(AssetDatabase db)
    {
        foreach (var bp in Bf4WeaponInfo.FindBlueprints(db))
        {
            Bf4WeaponInfo w;
            try { w = Bf4WeaponInfo.Read(db, bp); } catch { continue; }
            if (w?.Mesh1p == null) continue;
            var meshes = new List<string> { w.Mesh1p };
            meshes.AddRange(w.Parts1p.Select(p => p.Mesh));
            var lines = new List<string>();
            foreach (var m in meshes)
            {
                if (!db.Res.TryGetValue(m, out var res)) continue;
                var set = db.ReadMeshSet(res);
                if (set.Lods.Count == 0) continue;
                var names = set.Lods[0].Sections.Select(s => s.MaterialName).Where(n => !string.IsNullOrEmpty(n));
                lines.Add($"{m.Split('/').Last()}[{string.Join(",", names)}]");
            }
            var all = string.Join(" ", lines);
            if (w.Category is "sniper" or "dmr" || all.Contains("lass", StringComparison.OrdinalIgnoreCase) || all.Contains("lens", StringComparison.OrdinalIgnoreCase) || all.Contains("scope", StringComparison.OrdinalIgnoreCase))
                Console.WriteLine($"{w.Category,-9} {w.Id,-12} aim {w.AimingController,-28} {all}");
        }
    }
}
