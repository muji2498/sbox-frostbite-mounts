using System;
using System.Linq;
using Frostbite;
using Frostbite.Levels;
static partial class Program
{
    /// <summary>levelsread {file of level names} - reads each level, one line each: meshes, spawns, animations, or the exception.</summary>
    static void RunLevelsRead(AssetDatabase db, string file)
    {
        foreach (var name in System.IO.File.ReadAllLines(file).Where(l => l.Length > 0))
        {
            try
            {
                var l = LevelReader.Read(db, name);
                Console.WriteLine($"{name}: {l.Meshes.Count} meshes, {l.SpawnPoints.Count} spawns, {l.Animations.Count} animations, terrain {(l.Terrain != null)}");
            }
            catch (Exception e) { Console.WriteLine($"{name}: FAILED {e.GetType().Name}: {e.Message}\n{e.StackTrace?.Split('\n').FirstOrDefault()}"); }
        }
    }
}
