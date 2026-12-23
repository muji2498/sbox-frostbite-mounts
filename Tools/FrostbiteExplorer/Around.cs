using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>around {level} {x} {y} {z} {radius} - the level's meshes and spawns placed within radius metres of a point (Frostbite axes).</summary>
    static void RunAround(AssetDatabase db, string levelName, float x, float y, float z, float radius)
    {
        var level = Frostbite.Levels.LevelReader.Read(db, levelName);
        var at = new System.Numerics.Vector3(x, y, z);
        foreach (var s in level.PlayerSpawns.Select(s => s.Translation).Where(p => System.Numerics.Vector3.Distance(new(p.x, p.y, p.z), at) < radius).Take(3))
            Console.WriteLine($"spawn {s.x:0.0} {s.y:0.0} {s.z:0.0}");
        foreach (var g in level.Meshes.Where(m => { var p = m.Transform.Translation; return System.Numerics.Vector3.Distance(new(p.x, p.y, p.z), at) < radius; })
            .GroupBy(m => m.Mesh).OrderByDescending(g => g.Count()))
        {
            var p = g.First().Transform.Translation;
            bool exists = db.Ebx.ContainsKey(g.Key);
            Console.WriteLine($"{g.Count(),4}x {g.Key} at {p.x:0.0} {p.y:0.0} {p.z:0.0}{(exists ? "" : "  (NO SUCH ASSET)")}");
        }
    }
}
