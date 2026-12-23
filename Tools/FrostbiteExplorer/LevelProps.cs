using System;
using System.Linq;
using Frostbite;
using Frostbite.Levels;
static partial class Program
{
    /// <summary>levelprops {level} - meshes with health that nothing in the level's logic moves or switches (prop candidates, before the size limit), and the parts each hides as damage-only.</summary>
    static void RunLevelProps(AssetDatabase db, string level)
    {
        var lr = LevelReader.Read(db, level);
        var candidates = lr.Meshes.Where(m => (m.Destructible >= 0 || m.Loose) && m.Mover < 0 && m.Animation < 0 && m.Enabled < 0 && m.Visible < 0
            && m.Breakable < 0 && m.Explosive < 0 && m.ShaderValues is not { Length: > 0 }).ToList();
        Console.WriteLine($"{candidates.Count} of {lr.Meshes.Count} meshes, {candidates.Count(m => m.Loose)} loose; with health but switched or moved: {lr.Meshes.Count(m => (m.Destructible >= 0 || m.Loose) && (m.Enabled >= 0 || m.Mover >= 0))}");
        foreach (var g in candidates.GroupBy(m => m.Mesh).OrderByDescending(g => g.Count()))
            Console.WriteLine($"  {g.Count(),4} {(g.First().Loose ? "loose " : "")}{g.Key}  health {DamageParts.HasHealth(db, g.Key)} damage parts [{string.Join(",", DamageParts.Of(db, g.Key).Order())}]");
    }
}
