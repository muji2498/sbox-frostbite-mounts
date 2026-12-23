using System;
using System.Linq;
using Frostbite;
using Frostbite.Levels;
using FrostbiteMounts.Bf4;
static partial class Program
{
    /// <summary>
    /// explosivedamage {level} {weapon blueprint...} - each of a level's explosive props: its materials, and for each
    /// weapon its round's material, the grid's damage relation and the hits it takes to set off.
    /// </summary>
    static void RunExplosiveDamage(AssetDatabase db, string level, string[] weapons)
    {
        var reader = LevelReader.Read(db, level);
        var grid = MaterialGrid.Of(db, level);
        Console.WriteLine(grid is null ? "no material grid" : "material grid read");
        var guns = weapons.Select(w => Bf4WeaponInfo.Read(db, w)).Where(w => w is not null).ToList();
        foreach (var e in reader.Explosives.Distinct())
        {
            Console.WriteLine($"health {e.Health} materials [{string.Join(",", e.Materials)}] {e.Effect?.Split('/').Last()}");
            foreach (var g in guns)
            {
                float damage = (g.Damage + g.DamageFar) * 0.5f;
                var rel = grid?.Damage(g.Material, e.Materials) ?? MaterialDamage.None;
                float dealt = rel.Apply(damage);
                Console.WriteLine($"  {g.Title,-14} mat {g.Material,3} dmg {damage,5:F1} -> x{rel.Multiplier} thr {rel.Threshold}: {dealt,6:F1}/hit, {(dealt > 0 ? Math.Ceiling(Math.Max(e.Health, 1) / dealt).ToString() : "never")} hits (was {Math.Ceiling(Math.Max(e.Health, 1) / damage)})");
            }
        }
    }
}
