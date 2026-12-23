using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
using FrostbiteMounts.Bf4;
static partial class Program
{
    /// <summary>
    /// firesurvey [filter] - every BF4 weapon's primary fire: its fire modes and rates, burst, delays, bolt action,
    /// hold and release, reload logic, overheat and shot counts, and the modifier types its unlocks carry.
    /// </summary>
    static void RunFireSurvey(AssetDatabase db, string filter)
    {
        EbxObject D(object v) => v switch { EbxObject o => o, EbxPointer { Internal: { } i } => i, _ => null };
        EbxObject Follow(object v)
        {
            if (D(v) is { } local) return local;
            if (v is not EbxPointer { External: { } x } || db.ResolveFileGuid(x.FileGuid, "") is not { } name) return null;
            var p = db.GetPartition(name);
            return p?.Objects.FirstOrDefault(o => o.InstanceGuid == x.ClassGuid) ?? p?.Root;
        }
        string Arr(EbxObject o, string f) => "[" + string.Join(",", o.GetArray(f).Select(x => x is float fl ? fl.ToString("0.##") : x?.ToString())) + "]";

        var modifierTypes = new Dictionary<string, int>();
        foreach (var bp in Bf4WeaponInfo.FindBlueprints(db).Where(b => filter == null || b.Contains(filter, StringComparison.OrdinalIgnoreCase)).OrderBy(b => b))
        {
            var part = db.GetPartition(bp);
            var data = part?.Objects.FirstOrDefault(o => o.Type == "SoldierWeaponData");
            var firing = Follow(data?["WeaponFiring"]);
            var fire = Follow(firing?["PrimaryFire"]);
            var logic = D(fire?["FireLogic"]);
            if (logic is null) continue;
            var shot = D(fire["Shot"]);
            var heat = D(fire["OverHeat"]);
            var bolt = D(logic["BoltAction"]);
            var hold = D(logic["HoldAndRelease"]);
            int type = logic.Get("FireLogicType", 0);
            var parts = new List<string>
            {
                $"type {type} {Arr(logic, "FireLogicTypeArray")}",
                $"rof {logic.Get("RateOfFire", 0f)}/{logic.Get("RateOfFireForBurst", 0f)}",
                $"burst {Convert.ToInt32(shot?["NumberOfBulletsPerBurst"] ?? 0)} gap {logic.Get("DelayBetweenBursts", 0f)}",
            };
            if (Convert.ToInt32(shot?["NumberOfBulletsPerShot"] ?? 1) is var perShot and not 1) parts.Add($"perShot {perShot}");
            if (Convert.ToInt32(shot?["NumberOfBulletsPerShell"] ?? 1) is var perShell and not 1) parts.Add($"perShell {perShell}");
            if (shot?.Get("SpawnDelay", 0f) is var spawn and > 0) parts.Add($"spawnDelay {spawn}");
            if (logic.Get("PreFireDelay", 0f) is var pre and > 0) parts.Add($"preFire {pre} hold {logic["PreFireRequireHold"]}");
            if (logic.Get("AutomaticDelay", 0f) is var auto and > 0) parts.Add($"autoDelay {auto}");
            if (logic.Get("ReloadLogic", 0) is var rl and not 0) parts.Add($"reloadLogic {rl}");
            parts.Add($"reloadType {logic["ReloadType"]} timers {Arr(logic, "ReloadTimerArray")} thr {logic["ReloadThreshold"]}");
            if (type == 1 || logic.GetArray("FireLogicTypeArray").Select(Convert.ToInt32).Contains(1))
                parts.Add($"bolt delay {bolt?["BoltActionDelay"]} time {bolt?["BoltActionTime"]} holdFire {bolt?["HoldBoltActionUntilFireRelease"]} holdZoom {bolt?["HoldBoltActionUntilZoomRelease"]} unzoom {bolt?["UnZoomOnBoltAction"]}");
            if (type == 4 || logic.GetArray("FireLogicTypeArray").Select(Convert.ToInt32).Contains(4))
                parts.Add($"hold max {hold?["MaxHoldTime"]} power {hold?["MinPowerModifier"]}-{hold?["MaxPowerModifier"]} +{hold?["PowerIncreasePerSecond"]}/s delay {hold?["Delay"]}");
            if (heat?.Get("HeatPerBullet", 0f) is var hpb and > 0) parts.Add($"heat {hpb}/shot drop {heat["HeatDropPerSecond"]} cool {heat["OverHeatPenaltyTime"]}");
            if (fire["UsePrimaryAmmo"] is false) parts.Add("ownAmmo");
            var ammo = D(fire["Ammo"]);
            if (ammo?.Get("AutoReplenishMagazine", false) == true) parts.Add($"replenish {ammo["AutoReplenishDelay"]}");
            Console.WriteLine($"{bp.Split('/').Last(),-18} {string.Join("  ", parts)}");

            foreach (var t in part.Objects.Select(o => o.Type).Where(t => t.EndsWith("Modifier")).Distinct())
                modifierTypes[t] = modifierTypes.GetValueOrDefault(t) + 1;
        }
        Console.WriteLine("modifier types (weapons carrying them): " + string.Join(", ", modifierTypes.OrderByDescending(k => k.Value).Select(k => $"{k.Key} {k.Value}")));
    }
}
