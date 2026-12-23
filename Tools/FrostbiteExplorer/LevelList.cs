using System;
using System.Linq;
using Frostbite;
using Frostbite.Levels;

static partial class Program
{
    /// <summary>levellist - every playable level, its menu name id and the loading screens next to it.</summary>
    static void RunLevelList(AssetDatabase db)
    {
        foreach (var level in LevelReader.FindLevels(db).OrderBy(x => x))
        {
            var folder = level[..level.LastIndexOf('/')];
            var file = level[(level.LastIndexOf('/') + 1)..];
            string name = null;
            try { name = LevelReader.Describe(db, level)?.NameId; } catch { }
            var loading = db.Res.Keys.Where(k => k.StartsWith(folder + "/ui/", StringComparison.OrdinalIgnoreCase) && k.Contains("loading", StringComparison.OrdinalIgnoreCase)).Take(2);
            Console.WriteLine($"{level} | {name} | {string.Join(", ", loading)} | {string.Join(",", LevelReader.GameModes(db, level))}");
        }
    }
}
