using System;
using System.Linq;
using Frostbite;
using Frostbite.Effects;
static partial class Program
{
    /// <summary>levelfx {level} - the level's placed effects (each once) and their emitters as read.</summary>
    static void RunLevelFx(AssetDatabase db, string levelName)
    {
        var level = Frostbite.Levels.LevelReader.Read(db, levelName);
        int emitters = 0, placed = 0;
        foreach (var g in level.Effects.GroupBy(e => e.Effect))
        {
            var list = EffectReader.Read(db, g.Key);
            emitters += list.Count; placed += list.Count * g.Count(e => e.AutoStart);
            Console.WriteLine($"{g.Key} x{g.Count()} auto {g.Count(e => e.AutoStart)}: {list.Count} emitters");
            foreach (var e in list) Console.WriteLine("    " + e);
        }
        Console.WriteLine($"{level.Effects.Count} effects, {emitters} distinct emitters, {placed} placed auto-start emitters");
    }
}
