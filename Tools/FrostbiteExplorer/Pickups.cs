using System;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
using FrostbiteMounts.Bf4;
static partial class Program
{
    /// <summary>pickups - every map pickup prefab (WeaponUnlockPickupEntityData), the weapons it hands out, and whether the weapon scan reads them.</summary>
    static EbxObject PDeref(object v) => v switch { EbxObject o => o, EbxPointer { Internal: { } i } => i, _ => null };

    static void RunPickups(AssetDatabase db)
    {
        var scanned = Bf4WeaponInfo.FindBlueprints(db).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var name in db.Ebx.Keys.Where(k => k.Contains("pickup", StringComparison.OrdinalIgnoreCase)).OrderBy(k => k))
        {
            EbxPartition part; try { part = db.GetPartition(name); } catch { continue; }
            var pickups = part?.Objects.Where(o => o.Type == "WeaponUnlockPickupEntityData").ToList();
            if (pickups == null || pickups.Count == 0) continue;
            foreach (var p in pickups)
                foreach (var data in p.GetArray("Weapons").Select(PDeref).Where(d => d != null))
                {
                    var unlock = PDeref(data["UnlockWeaponAndSlot"]);
                    string weapon = unlock?["Weapon"] is EbxPointer { External: { } e } ? db.ResolveFileGuid(e.FileGuid, "") ?? e.FileGuid.ToString() : "?";
                    var extras = unlock?.GetArray("UnlockAssets").OfType<EbxPointer>().Select(u => u.External is { } x ? (db.ResolveFileGuid(x.FileGuid, "") ?? "?").Split('/').Last() : "?") ?? Enumerable.Empty<string>();
                    string blueprint = null; Bf4WeaponInfo info = null; string err = null;
                    if (weapon != "?" && db.GetPartition(weapon) is { } wp)
                    {
                        // the unlock asset names the blueprint it unlocks
                        blueprint = wp.Objects.Select(o => o["WeaponBlueprint"] ?? o["Blueprint"]).OfType<EbxPointer>().Select(b => b.External is { } x ? db.ResolveFileGuid(x.FileGuid, "") : null).FirstOrDefault(b => b != null);
                        try { info = Bf4WeaponInfo.Read(db, blueprint ?? weapon); } catch (Exception ex) { err = ex.Message; }
                    }
                    Console.WriteLine($"{name.Split('/').Last(),-58} {weapon} -> bp {blueprint ?? "-"} scanned {(blueprint != null && scanned.Contains(blueprint))} read {(info != null ? $"{info.Category} mesh1p {info.Mesh1p != null}" : err ?? "null")} unlocks [{string.Join(", ", extras)}] slot {unlock?.Get("Slot", -1)}");
                }
        }
    }
}
