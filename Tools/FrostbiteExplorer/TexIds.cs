using System;
using System.Linq;
using Frostbite;
using Frostbite.Ui;

partial class Program
{
    // Texture ids containing a text, with their atlas and region.
    static void RunTexIds(AssetDatabase db, string text)
    {
        foreach (var (id, r) in UiLibrary.Of(db).TextureRegions.Where(kv => kv.Key.Contains(text, StringComparison.OrdinalIgnoreCase)).OrderBy(kv => kv.Key))
            Console.WriteLine($"{id}: {r}");
    }
}

partial class Program
{
    // A movie's icon sheet: each label's image, part of it and size.
    static void RunIcons(AssetDatabase db, string movie, string sprite)
    {
        foreach (var (label, icon) in UiLibrary.Of(db).Icons(movie, sprite))
            Console.WriteLine($"{label}: {icon.Image} {icon.Min}-{icon.Max} size {icon.Size}");
    }
}

partial class Program
{
    // A level's minimap: its picture and the box it covers.
    static void RunMinimap(AssetDatabase db, string level)
    {
        Console.WriteLine(Frostbite.Levels.LevelMinimap.Read(db, level)?.ToString() ?? "none");
        // Every minimap of the level, with the boxes and shapes it holds.
        foreach (var name in db.FindByRootType(level[..(level.LastIndexOf('/') + 1)], "Minimap2DTextureAsset"))
        {
            var part = db.GetPartition(name);
            Console.WriteLine($"{name} size {part.Root["OutputSize"]}");
            foreach (var o in part.Objects.Where(o => o.Type is "OBBData" or "VolumeVectorShapeData"))
            {
                Console.WriteLine($"  {o.Type}");
                Dump(o, "    ", 0, new System.Collections.Generic.HashSet<object>());
            }
        }
    }
}
