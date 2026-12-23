using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    static void Run3pBank(AssetDatabase db, string id)
    {
        var lib = AntLibrary.Load(db, null);
        var bank = AntLibrary.LoadBank(db, $"animations/antanimations/gameplay/weapons/{id}/{id}_3p_antstate_chunk");
        if (bank == null) { Console.WriteLine("no 3p bank"); return; }
        Console.WriteLine($"{bank.Objects.Count} objects: {string.Join(", ", bank.Objects.GroupBy(o => o.Type).Select(g => $"{g.Key}x{g.Count()}"))}");
        foreach (var o in bank.Objects.Where(o => o.Type.EndsWith("AnimationAsset")))
        {
            AntClip c = null; try { c = lib.Decode(o); } catch { }
            var names = c?.Channels.Select(x => x.Name).Distinct().ToList();
            Console.WriteLine($"  {o.Type,-20} {o.Name,-30} add {o.Get("Additive", false),-5} {(c == null ? "-" : $"{c.FrameCount}fr ch{c.Channels.Count} bones: {string.Join(",", names.Take(6))}{(names.Count > 6 ? "..." : "")}")}");
        }
    }
}
