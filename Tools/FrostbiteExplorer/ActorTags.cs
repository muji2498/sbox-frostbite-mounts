using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    /// <summary>actortags {contains} - sequence actors whose monitored tags match, with times and clips.</summary>
    static void RunActorTags(AssetDatabase db, string contains)
    {
        var lib = AntLibrary.Load(db, null);
        int n = 0;
        foreach (var actor in lib.Set.Objects.Where(o => o.Type == "SequenceActorData"))
        {
            var set = lib.Set.Embedded(actor, "Tags").FirstOrDefault();
            if (set == null) continue;
            var tags = lib.Set.Embedded(set, "MonitoredTags").Concat(lib.Set.Embedded(set, "BranchOutTags")).ToList();
            if (contains != "*" && !tags.Any(t => Describe(lib, t).Contains(contains, StringComparison.OrdinalIgnoreCase) || (t.Name ?? "").Contains(contains, StringComparison.OrdinalIgnoreCase))) continue;
            if (n++ > 10) break;
            Console.WriteLine($"== actor {actor.Name} {Short(actor.Guid)} len {actor["Length"]}");
            foreach (var t in tags) Console.WriteLine($"   tag {t.Type} {t.Name} {Short(t.Guid)} {Describe(lib, t)}");
            foreach (var tr in lib.Set.Embedded(actor, "Tracks"))
                foreach (var a in lib.Set.Embedded(tr, "Anims"))
                    Console.WriteLine($"   anim {Describe(lib, a)}");
        }
    }
}
