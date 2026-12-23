using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    static void RunActorTagsRaw(AssetDatabase db)
    {
        var lib = AntLibrary.Load(db, null);
        int n = 0;
        foreach (var actor in lib.Set.Objects.Where(o => o.Type == "SequenceActorData"))
        {
            var v = actor["Tags"];
            if (v is long l && l == 0) continue;
            if (v is object[] a && a.Length == 0) continue;
            if (n++ > 6) break;
            Console.WriteLine($"== {actor.Name} Tags raw = {Describe(lib, v)} ({v?.GetType().Name})");
            foreach (var t in lib.Set.Embedded(actor, "Tags")) Console.WriteLine($"   {t.Type} {t.Name} {Describe(lib, t)}");
        }
        Console.WriteLine($"actors with tags: {lib.Set.Objects.Count(o => o.Type == "SequenceActorData" && !(o["Tags"] is long l2 && l2 == 0) && !(o["Tags"] is object[] a2 && a2.Length == 0))}");
    }
}
