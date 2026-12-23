using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    /// <summary>tagtracks {tag name} - the sequence tracks that fire a tag, with their timing.</summary>
    static void RunTagTracks(AssetDatabase db, string name)
    {
        var lib = AntLibrary.Load(db, null);
        var tags = lib.Set.Objects.Where(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase)).Select(o => o.Guid).ToHashSet();
        foreach (var actor in lib.Set.Objects.Where(o => o.Type == "SequenceActorData"))
            foreach (var t in lib.Set.Embedded(actor, "Tracks"))
            {
                if (!RefsOf(t).Any(tags.Contains) && !t.Fields.Keys.Any(k => lib.Set.Embedded(t, k).Any(e => RefsOf(e).Any(tags.Contains)))) continue;
                Console.WriteLine($"actor {actor.Name} {Short(actor.Guid)} track {t.Type}: {Describe(lib, t)}");
                foreach (var k in t.Fields.Keys) foreach (var e in lib.Set.Embedded(t, k)) Console.WriteLine($"   {k}: {e.Type} {Describe(lib, e)}");
                foreach (var p in (_antRefsFor(lib, actor))) Console.WriteLine($"   ^ {p.Type} {p.Name} {Short(p.Guid)}");
            }
    }
    static System.Collections.Generic.List<AntObject> _antRefsFor(AntLibrary lib, AntObject o) { BuildRefs(lib); return _antRefs.TryGetValue(o.Guid, out var l) ? l : new(); }
}
