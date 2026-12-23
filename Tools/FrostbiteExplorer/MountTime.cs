using System;
using System.Diagnostics;
using System.Linq;
using Frostbite;

static partial class Program
{
    static void RunMountTime(AssetDatabase db)
    {
        var sw = Stopwatch.StartNew();
        int textures = db.Res.Values.Count(db.IsTexture);
        Console.WriteLine($"textures {textures}: {sw.ElapsedMilliseconds}ms"); sw.Restart();
        var blueprints = FrostbiteMounts.Bf4.Bf4WeaponInfo.FindBlueprints(db).ToList();
        Console.WriteLine($"blueprints {blueprints.Count}: {sw.ElapsedMilliseconds}ms"); sw.Restart();
        int read = 0;
        foreach (var b in blueprints) { try { if (FrostbiteMounts.Bf4.Bf4WeaponInfo.Read(db, b) is not null) read++; } catch { } }
        Console.WriteLine($"weapons {read}: {sw.ElapsedMilliseconds}ms"); sw.Restart();
        var levels = Frostbite.Levels.LevelReader.FindLevels(db).ToList();
        Console.WriteLine($"levels {levels.Count}: {sw.ElapsedMilliseconds}ms"); sw.Restart();
        var sounds = db.FindByRootType("objects/", "SoundPatchConfigurationAsset").Count();
        Console.WriteLine($"prop sounds {sounds}: {sw.ElapsedMilliseconds}ms");
    }
}
