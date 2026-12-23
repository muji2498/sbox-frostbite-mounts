using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    static void RunDofMap(AssetDatabase db, string id)
    {
        var lib = AntLibrary.Load(db, null);
        var b3 = AntLibrary.LoadBank(db, $"animations/antanimations/gameplay/weapons/{id}/{id}_3p_antstate_chunk");
        foreach (var name in new[] { "Reload_NoAddon_Stand Anim", "IK_NoAddon_StandPose Anim" })
        {
            var o = b3.Objects.First(x => x.Name == name && !x.Get("Additive", false));
            var ctl = lib.ClipFor(o);
            var hier = lib.Set.Objects.First(x => ctl["Target"] is Guid t && x.Guid == t);
            Console.WriteLine($"{name}: {o.Type} quats {o["NumQuats"] ?? o["QuatCount"]} vecs {o["NumVec3"] ?? o["Vec3Count"]} hierarchy {hier.Type} layouts {(hier["LayoutAssets"] as object[]).Length}");
            int total = 0;
            foreach (var lid in (hier["LayoutAssets"] as object[]).OfType<Guid>())
            {
                var l = lib.Set.Objects.FirstOrDefault(x => x.Guid == lid) ?? lib.Set.Objects.FirstOrDefault(x => lib.Set.GuidMap.TryGetValue(lid, out var s) && x.Guid == s);
                var slots = (l?["Slots"] as object[])?.OfType<AntObject>().ToList();
                Console.WriteLine($"   layout {lid} {(l == null ? "MISSING" : l.Type + " " + (slots == null ? string.Join(", ", l.Fields.Select(kv => kv.Key + "=" + Fmt2(kv.Value))) : $"{slots.Count} slots: {string.Join(" ", slots.Take(8).Select(s => s["Name"]))}"))}");
                total += slots?.Count ?? 0;
            }
            var dof = lib.Set.Objects.First(x => x.Type == "ChannelToDofAsset" && ctl["ChannelToDofAsset"] is Guid g && x.Guid == g);
            var idx = dof["IndexData"] as byte[];
            Console.WriteLine($"   total slots {total}; index {idx.Length}: {string.Join(" ", idx)}");
            foreach (var kv in hier.Fields) Console.WriteLine($"   hier {kv.Key} = {Fmt2(kv.Value)}");
        }
    }
}

