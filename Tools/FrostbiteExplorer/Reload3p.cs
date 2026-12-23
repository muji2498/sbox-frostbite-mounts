using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
using Frostbite.Ebx;
using Frostbite.Resources;
static partial class Program
{
    static void RunReload3p(AssetDatabase db, string id)
    {
        var lib = AntLibrary.Load(db, null);
        var rig = new AntRig(Skeleton.FromEbx("w", new EbxReader(db.GetEbxData("animations/skeletons/weapon/weaponske01")).ReadPartition().Root));
        var b3 = AntLibrary.LoadBank(db, $"animations/antanimations/gameplay/weapons/{id}/{id}_3p_antstate_chunk");
        foreach (var o in b3.Objects.Where(o => o.Name.StartsWith("Reload_NoAddon")))
        {
            var c = lib.Decode(o);
            int root = rig.Index["Wep_Root"];
            BonePose[] At(int f) { var m = rig.Sample(c, f); var inv = m[root].Inverse(); return m.Select(p => inv.Then(p)).ToArray(); }
            var f0 = At(0);
            var travel = new float[rig.Skeleton.BoneCount]; var rootTravel = 0f; var r0 = rig.Sample(c, 0)[root].Position;
            for (int f = 0; f < c.FrameCount; f++) { var m = At(f); for (int b = 0; b < travel.Length; b++) travel[b] = Math.Max(travel[b], Vector3.DistanceBetween(m[b].Position, f0[b].Position)); rootTravel = Math.Max(rootTravel, Vector3.DistanceBetween(rig.Sample(c, f)[root].Position, r0)); }
            Console.WriteLine($"{o.Name} {o.Type} {c.FrameCount}fr ch {c.Channels.Count} root travel {rootTravel * 100:0}cm: {string.Join(", ", travel.Select((d, b) => (d, b)).Where(x => x.d > 0.005f).OrderByDescending(x => x.d).Take(8).Select(x => $"{rig.Skeleton.BoneNames[x.b]} {x.d * 100:0.0}cm"))}");
            var chl = lib.Channels(o); Console.WriteLine($"   quats {o["NumQuats"]} vec3 {o["NumVec3"]} floatvec {o["NumFloatVec"]} chlist {chl.Count}: " + string.Join(" ", chl.Select((x, i) => $"{i}:{x.Name}.{x.Kind.ToString()[0]}")));
            var dofId = lib.ClipFor(o)?["ChannelToDofAsset"]; var dofAsset = lib.Set.ByGuid.Values.FirstOrDefault(x => x.Type == "ChannelToDofAsset" && (Equals(x.Guid, dofId) || lib.Set.GuidMap.TryGetValue(x.Guid, out var sh) && Equals(sh, dofId)));
            var d1 = lib.Set.Objects.FirstOrDefault(x => x.Type == "ChannelToDofAsset" && (dofId is Guid gg) && (x.Guid == gg));
            Console.WriteLine($"   dof asset {dofId} found {d1 != null}"); if (d1 != null) foreach (var kv in d1.Fields) Console.WriteLine($"      {kv.Key} = {Fmt2(kv.Value)}");
            var magCh = c.Channels.Where(x => x.Name == "Wep_Mag").Select(x => x.Kind == AntChannelKind.Position ? $"t {V(x.Positions[0])}..{V(x.Positions[x.Positions.Length / 2])}" : $"q {x.Rotations[0]}");
            Console.WriteLine("   mag channels: " + string.Join(" | ", magCh));
            Console.WriteLine("   channel names: " + string.Join(",", c.Channels.Select(x => x.Name).Distinct().Take(20)));
        }
    }
}


