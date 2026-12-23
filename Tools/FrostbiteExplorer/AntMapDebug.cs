using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    static void RunAntMapDebug(AssetDatabase db)
    {
        var lib = AntLibrary.Load(db, Console.WriteLine);
        foreach (var kv in lib.Set.GuidMap.Take(5)) Console.WriteLine($"map {kv.Key} -> {kv.Value}");
        var bank = AntLibrary.LoadBank(db, "animations/antanimations/gameplay/weapons/ak12/ak12_antstate_chunk");
        var idle = bank.Objects.First(o => o.Name == "ReloadClipEmpty Anim");
        var b = idle.Guid.ToByteArray();
        Console.WriteLine($"anim guid {idle.Guid} bytes {BitConverter.ToString(b)}");
        // look for the 16 raw bytes, and a byte-swapped form, anywhere in the level bank map
        foreach (var kv in lib.Set.GuidMap)
        {
            var k = kv.Key.ToByteArray();
            if (k.SequenceEqual(b)) Console.WriteLine("exact match -> " + kv.Value);
            if (k.Reverse().SequenceEqual(b)) Console.WriteLine("reversed match -> " + kv.Value);
            if (k.Skip(8).SequenceEqual(b.Skip(8))) Console.WriteLine($"tail match {kv.Key} -> {kv.Value}");
        }
        var names = lib.Set.Objects.Where(o => o.Type == "ClipControllerData" && (o.Name?.Contains("AK12", StringComparison.OrdinalIgnoreCase) ?? false)).Take(10);
        foreach (var n in names) Console.WriteLine($"cc {n.Name} anim {n["Anim"]} target {n["Target"]}");
        Console.WriteLine("cc named Reload*: " + string.Join(", ", lib.Set.Objects.Where(o => o.Type == "ClipControllerData" && (o.Name?.StartsWith("ReloadClipEmpty") ?? false)).Take(8).Select(o => o.Name + "=" + o["Anim"])));
    }
}
