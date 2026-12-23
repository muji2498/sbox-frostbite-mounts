using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    /// <summary>firegraph {root name} {gun ids...} - the clip controllers the animation graph reaches from a root for each gun.</summary>
    static void RunFireGraph(AssetDatabase db, string rootName, string[] ids)
    {
        var lib = AntLibrary.Load(db, null);
        var roots = rootName.Split(",").Select(lib.Named).Where(r => r != null).ToList();
        var root = roots[0];
        foreach (var id in ids)
        {
            var bank = AntLibrary.LoadBank(db, $"animations/antanimations/gameplay/weapons/{id}/{id}_antstate_chunk");
            if (bank == null) { Console.WriteLine($"{id}: no bank"); continue; }
            var weapon = lib.WeaponAssetFor(bank);
            var state = lib.WeaponState(weapon);
            var own = bank.Objects.Select(o => lib.Set.GuidMap.TryGetValue(o.Guid, out var s) ? s : o.Guid).ToHashSet();
            if (root.Type == "StateflowData")
            {
                Console.WriteLine($"== {id} {weapon?.Name} [{string.Join(" ", state.Values)}]");
                foreach (var n in (root["Nodes"] as object[] ?? Array.Empty<object>()).OfType<Guid>().Select(g => (lib.Set.ByGuid.TryGetValue(g, out var nn) ? nn : null)).Where(n => n != null))
                {
                    var cs = lib.Reachable(n, state);
                    Console.WriteLine($"   {n.Name,-32} {string.Join(", ", cs.Select(c => c.Name + (c["Anim"] is Guid a && own.Contains(a) ? "(own)" : lib.SharedAnimation(c.Name) != null ? "(shared)" : "(?)")).Distinct().Take(12))}");
                }
                continue;
            }
            var ctrls = roots.SelectMany(r => lib.Reachable(r, state).Select(c => (r, c))).ToList();
            Console.WriteLine($"{id,-10} {weapon?.Name,-12} [{string.Join(" ", state.Values)}] -> {string.Join(", ", ctrls.Select(rc => rc.r.Name.Replace("Wep_","").Replace("FireChooser","") + ":" + rc.c.Name + (rc.c["Anim"] is Guid a && own.Contains(a) ? "(own)" : lib.SharedAnimation(rc.c.Name) != null ? "(shared)" : "(?)")).Distinct())}");
        }
    }
}
