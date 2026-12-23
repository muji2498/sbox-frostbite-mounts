using System;
using Frostbite;
using Frostbite.Levels;
static partial class Program
{
    /// <summary>levelnames - every level with its menu name and thumbnail.</summary>
    static void RunLevelNames(AssetDatabase db)
    {
        var text = Localization.Load(db);
        foreach (var level in LevelReader.FindLevels(db))
        {
            var d = LevelReader.Describe(db, level);
            var file = level[(level.LastIndexOf('/') + 1)..].ToLowerInvariant();
            var thumb = file.StartsWith("mp_") ? $"ui/art/menu/levelthumbs/mp_thumbnail_generaluse_{file[3..]}" : d is { SortIndex: >= 0 } ? $"ui/art/menu/sp/sp_campaignscreenshot_level-{d.SortIndex + 1:00}" : null;
            Console.WriteLine($"{level,-40} {d?.NameId,-32} {Localization.TitleCase(text?[d?.NameId]),-24} thumb {(thumb != null && db.Res.ContainsKey(thumb) ? thumb : "MISSING " + thumb)}");
        }
    }
}
