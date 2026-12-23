using System;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    /// <summary>zoommods {weapon partition} - each modifier set's unlock and the zoom level modifiers in it (level, its zoom, the mesh's RenderFov).</summary>
    static void RunZoomMods(AssetDatabase db, string name)
    {
        var part = db.GetPartition(name);
        EbxObject D(object p) => p is EbxPointer { Internal: { } i } ? i : p as EbxObject;
        var guids = db.Ebx.Keys.Where(k => k.StartsWith(name[..name.LastIndexOf('/')], StringComparison.OrdinalIgnoreCase) || k.Contains("/common/", StringComparison.OrdinalIgnoreCase) && k.Contains("unlock", StringComparison.OrdinalIgnoreCase))
            .Select(k => (k, root: db.GetPartition(k)?.Root)).Where(x => x.root is not null).GroupBy(x => x.root.InstanceGuid).ToDictionary(g => g.Key, g => g.First().k);
        foreach (var data in part.Objects.Where(o => o.Type == "SoldierWeaponData"))
            foreach (var entry in data.GetArray("WeaponModifierData").Select(D).Where(e => e is not null))
            {
                var g = entry["UnlockAssetGuid"] is Guid u ? u : Guid.Empty;
                var mods = entry.GetArray("Modifiers").Select(D).Where(m => m?.Type == "WeaponZoomLevelModifier").ToList();
                if (mods.Count == 0) continue;
                Console.WriteLine($"{(guids.TryGetValue(g, out var n) ? n : g.ToString())}: " + string.Join("  ", mods.Select(m => $"[{m["ZoomLevelIndex"]}] {(m["ZoomLevel"] is EbxPointer { External: { } e } ? db.ResolveFileGuid(e.FileGuid)?.Split('/').Last() : "-")} render {D(m["WeaponZoomLevel"])?["RenderFov"]}")));
            }
    }
}
