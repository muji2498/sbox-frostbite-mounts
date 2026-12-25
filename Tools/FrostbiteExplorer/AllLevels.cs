using System;
using System.Linq;
using Frostbite;
using Frostbite.Levels;
static partial class Program
{
    /// <summary>levelsread {file of level names} - reads each level, one line each: what it places, what it leaves out (sub worlds, instances without placements), or the exception.</summary>
    static void RunLevelsRead(AssetDatabase db, string file)
    {
        foreach (var name in System.IO.File.ReadAllLines(file).Where(l => l.Length > 0))
        {
            try
            {
                var l = LevelReader.Read(db, name);
                Console.WriteLine($"{name}: {l.Meshes.Count} meshes ({l.Meshes.Select(m => m.Mesh).Distinct().Count()} distinct), {l.SpawnPoints.Count} spawns, {l.Animations.Count} animations, terrain {(l.Terrain != null)}, {l.Lights.Count} lights, {l.Effects.Count} effects, {l.Movers.Count} movers | {l.GameMode}, {l.Skipped.Count(k => k.Key.StartsWith("sub world not loaded"))} sub worlds not loaded, {l.Skipped.Where(k => k.Key.StartsWith("static model group")).Sum(k => k.Value)} instances without placements, {l.Skipped.Where(k => k.Key.Contains("ReferenceObjectData")).Sum(k => k.Value)} references skipped, {l.Warnings.Count} warnings");
            }
            catch (Exception e) { Console.WriteLine($"{name}: FAILED {e.GetType().Name}: {e.Message}\n{e.StackTrace?.Split('\n').FirstOrDefault()}"); }
        }
    }

    /// <summary>waits {file of level names} - what each level leaves out as waiting for its logic to spawn it.</summary>
    static void RunWaits(AssetDatabase db, string file)
    {
        foreach (var name in System.IO.File.ReadAllLines(file).Where(l => l.Length > 0))
        {
            var l = LevelReader.Read(db, name);
            var waits = l.Skipped.Where(k => k.Key.StartsWith("waits to be spawned")).OrderByDescending(k => k.Value).ToList();
            Console.WriteLine($"## {name}: {l.Meshes.Count} meshes, {l.SpawnPoints.Count} spawns, {l.Lights.Count} lights, {l.Effects.Count} effects, {waits.Sum(w => w.Value)} waiting");
            foreach (var (what, count) in waits) Console.WriteLine($"  {count} {what["waits to be spawned: ".Length..]}");
        }
    }
}
