using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    /// <summary>animcandidates {controller names...} - every shared bank object with the id a controller's Anim names.</summary>
    static void RunAnimCandidates(AssetDatabase db, string[] names)
    {
        var lib = AntLibrary.Load(db, null);
        var shared = (System.Collections.Generic.List<AntBank>)typeof(AntLibrary).GetField("_shared", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(lib);
        foreach (var n in names)
            foreach (var c in lib.Set.Objects.Where(o => o.Type == "ClipControllerData" && o.Name == n).Take(3))
            {
                var anim = (Guid)c["Anim"];
                Console.WriteLine($"{n} {Short(c.Guid)} anim {Short(anim)} fps {c["FPS"]} ticks {c["NumTicks"]}");
                for (int i = 0; i < shared.Count; i++)
                    foreach (var o in shared[i].Objects.Where(o => o.Guid == anim || Short(o.Guid) == Short(anim)))
                        Console.WriteLine($"   bank {i} ({shared[i].Objects.Count} objs): {o.Type} {o.Name}");
            }
    }
}
