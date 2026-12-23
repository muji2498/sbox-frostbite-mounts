using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>combatareas {level} - the outlines its game modes' combat areas take (see LevelCombatAreas).</summary>
    static void RunCombatAreas(AssetDatabase db, string level)
    {
        Console.WriteLine("modes: " + string.Join(", ", Frostbite.Levels.LevelReader.GameModes(db, level)));
        foreach (var a in Frostbite.Levels.LevelCombatAreas.Read(db, level))
            Console.WriteLine($"{a.Length} points x {a.Min(p => p.x):0}..{a.Max(p => p.x):0} y {a.Min(p => p.y):0}..{a.Max(p => p.y):0} z {a.Min(p => p.z):0}..{a.Max(p => p.z):0}");
    }
}
