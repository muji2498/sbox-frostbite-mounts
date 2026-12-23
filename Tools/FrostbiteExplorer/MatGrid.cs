using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    /// <summary>
    /// matgrid {grid} [packed packed] - a level's material grid: its index map, the grid's size and each row's damage
    /// relations; given two packed MaterialDecls (hex), the damage relation between them.
    /// </summary>
    static void RunMatGrid(AssetDatabase db, string name, string[] pair)
    {
        var grid = db.GetPartition(name).Objects.First(o => o.Type == "MaterialGridData");
        var map = grid.GetArray("MaterialIndexMap").Select(Convert.ToInt32).ToList();
        var rows = grid.GetArray("InteractionGrid").Select(EbxObject.From).ToList();
        var props = grid.GetArray("MaterialProperties").Select(EbxObject.From).ToList();
        Console.WriteLine($"index map {map.Count}, {map.Count(v => v != 0)} non-zero, max {map.Max()}; grid {rows.Count} rows x {rows.Select(r => r.GetArray("Items").Count).Distinct().Select(n => n.ToString()).Aggregate((a, b) => a + "/" + b)}; properties {props.Count}");
        Console.WriteLine("map: " + string.Join(" ", map.Select((v, i) => (v, i)).Where(t => t.v != 0).Select(t => $"{t.i}->{t.v}")));

        string Damage(EbxObject item)
        {
            var all = item.GetArray("PhysicsMaterialProperties").Concat(item.GetArray("PhysicsPropertyProperties")).Select(EbxObject.From).Where(o => o is not null);
            var d = all.FirstOrDefault(o => o.Type == "MaterialRelationDamageData");
            return d is null ? "-" : $"x{d["DamageProtectionMultiplier"]} thr{d["DamageProtectionThreshold"]} pen{d["DamagePenetrationMultiplier"]}";
        }

        if (pair.Length >= 2)
        {
            foreach (var p in pair)
            {
                uint v = Convert.ToUInt32(p, 16);
                Console.WriteLine($"{p}: bytes {v & 0xFF} {(v >> 8) & 0xFF} {(v >> 16) & 0xFF} {v >> 24}; low16 {v & 0xFFFF} high16 {v >> 16}");
            }
            return;
        }
        for (int r = 0; r < rows.Count; r++)
        {
            var items = rows[r].GetArray("Items").Select(EbxObject.From).ToList();
            var text = items.Select((it, c) => (c, d: Damage(it))).Where(t => t.d != "-" && !t.d.StartsWith("x1 ") && !t.d.StartsWith("x0 ")).Select(t => $"{t.c}:{t.d}");
            Console.WriteLine($"row {r}: {items.Count} items; {string.Join("  ", text)}");
        }
    }
}
