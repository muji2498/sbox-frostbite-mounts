using System;
using System.Linq;
using Frostbite;
using Frostbite.Levels;
static partial class Program
{
    /// <summary>animcheck {level} - placed meshes whose animation index falls outside the level's animations.</summary>
    static void RunAnimCheck(AssetDatabase db, string name)
    {
        var level = LevelReader.Read(db, name);
        Console.WriteLine($"{level.Animations.Count} animations, {level.Meshes.Count(m => m.Animation >= 0)} animated meshes");
        foreach (var g in level.Meshes.Where(m => m.Animation >= level.Animations.Count).GroupBy(m => (m.Mesh, m.Animation)).Take(10))
            Console.WriteLine($"  bad {g.Key.Animation} x{g.Count()} {g.Key.Mesh}");
    }
}
