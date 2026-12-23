using System;
using System.Linq;
using Frostbite;
using Frostbite.Levels;
static partial class Program
{
    /// <summary>modearea {level} [mode ...] - each game mode's spawns (metres) and the box they span; every mode the level has when none is named.</summary>
    static void RunModeArea(AssetDatabase db, string name, string[] modes)
    {
        if (modes.Length == 0) modes = LevelReader.GameModes(db, name).ToArray();
        foreach (var mode in modes)
        {
            var level = LevelReader.Read(db, name, mode);
            var at = level.SpawnPoints.Select(s => s.Transform.Translation).ToList();
            Console.WriteLine($"{level.GameMode}: {at.Count} spawns, {level.Meshes.Count} meshes");
            foreach (var kv in level.Skipped.Where(k => k.Key.StartsWith("spawns parked"))) Console.WriteLine($"  {kv.Key}");
            if (at.Count == 0) continue;
            Console.WriteLine($"  spawns x {at.Min(v => v.x):F0}..{at.Max(v => v.x):F0} y {at.Min(v => v.y):F0}..{at.Max(v => v.y):F0} z {at.Min(v => v.z):F0}..{at.Max(v => v.z):F0}");
            foreach (var p in at.Take(12)) Console.WriteLine($"    {p.x:F0}, {p.y:F0}, {p.z:F0}");
            var first = at[0];
            var near = level.Meshes.Count(m => (m.Transform.Translation - first).Length < 60);
            var ys = level.Meshes.Select(m => m.Transform.Translation.y).OrderBy(y => y).ToList();
            Console.WriteLine($"  {near} meshes within 60 m of the first spawn; mesh y 5% {ys[ys.Count / 20]:F0}, median {ys[ys.Count / 2]:F0}, 95% {ys[ys.Count * 19 / 20]:F0}");
        }
    }
}
