using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>logicsounds {level} - the sounds a level's logic, breakables and explosives play once, and whether the mount registers them.</summary>
    static void RunLogicSounds(AssetDatabase db, string level)
    {
        var lr = Frostbite.Levels.LevelReader.Read(db, level);
        var sounds = lr.Logic.Where(n => n.Kind == Frostbite.Levels.LevelLogicKind.Sound).Select(n => n.Asset)
            .Concat(lr.Explosives.Select(e => e.Sound)).Where(s => s != null).Distinct().OrderBy(s => s);
        foreach (var s in sounds)
        {
            bool amb = (s.Contains("sound/level", StringComparison.OrdinalIgnoreCase) || s.Contains("sound/objects/", StringComparison.OrdinalIgnoreCase))
                && !s.EndsWith("_wave", StringComparison.OrdinalIgnoreCase) && !s.EndsWith("_wav", StringComparison.OrdinalIgnoreCase);
            bool game = s.StartsWith("sound/explosions/", StringComparison.OrdinalIgnoreCase) || s.StartsWith("sound/vehicles/", StringComparison.OrdinalIgnoreCase)
                || (s.StartsWith("sound/levels/", StringComparison.OrdinalIgnoreCase) && s.Contains("/sfx/", StringComparison.OrdinalIgnoreCase));
            bool once = System.Text.RegularExpressions.Regex.IsMatch(s, @"(^|/)sound/(destruction|gamesounds|ui|bullet_craft)/", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            Console.WriteLine($"{(amb || game || once ? "ok     " : "MISSING")} {s}");
        }
    }
}
