using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
using Frostbite.Ebx;
using Frostbite.Resources;
static partial class Program
{
    static void RunPose3p(AssetDatabase db, string id)
    {
        var lib = AntLibrary.Load(db, null);
        Skeleton L(string n) => Skeleton.FromEbx(n, new EbxReader(db.GetEbxData(n)).ReadPartition().Root);
        var wrig = new AntRig(L("animations/skeletons/weapon/weaponske01"));
        var frig = new AntRig(L("animations/skeletons/warsaw1pantske01"));
        var b1 = AntLibrary.LoadBank(db, $"animations/antanimations/gameplay/weapons/{id}/{id}_antstate_chunk");
        var b3 = AntLibrary.LoadBank(db, $"animations/antanimations/gameplay/weapons/{id}/{id}_3p_antstate_chunk");
        var idle1 = lib.Decode(b1.Objects.First(o => o.Name == "IdlePose Anim" && !o.Get("Additive", false)));
        var stand = b3.Objects.First(o => o.Name == "IK_NoAddon_StandPose Anim" && !o.Get("Additive", false));
        var reload = b3.Objects.First(o => o.Name == "Reload_NoAddon_Stand Anim");
        var s3 = lib.Decode(stand);
        Console.WriteLine($"stand channels: {string.Join(" ", s3.Channels.Select(c => c.Name + (c.Kind == AntChannelKind.Rotation ? ".q" : ".t")))}");
        var clipCtl = lib.ClipFor(stand); Console.WriteLine($"stand ctl target {clipCtl?["Target"]}  1p ctl target {lib.ClipFor(b1.Objects.First(o => o.Name == "IdlePose Anim"))?["Target"]}");
        var m1 = frig.Sample(idle1, 0); var r1 = m1[frig.Index["Wep_Root"]].Inverse();
        var m3 = wrig.Sample(s3, 0); var r3 = m3[wrig.Index["Wep_Root"]].Inverse();
        foreach (var n in new[] { "Wep_Root", "Wep_Mag", "Wep_Trigger", "Wep_Slide", "Wep_Extra1", "Wep_Physic1" })
            Console.WriteLine($"{n,-12} 1p {V(r1.Then(m1[frig.Index[n]]).Position)}  3p {V(r3.Then(m3[wrig.Index[n]]).Position)}  3p-raw {V(m3[wrig.Index[n]].Position)}  parent {wrig.Skeleton.Parents[wrig.Index[n]]}");
        var c3 = s3.Channels.Where(c => c.Name == "Wep_Mag").ToList();
        foreach (var c in c3) Console.WriteLine($"  Wep_Mag {c.Kind} {(c.Kind == AntChannelKind.Position ? V(c.Positions[0]) : c.Rotations[0].ToString())}");
        var i1m = idle1.Channels.Where(c => c.Name == "Wep_Mag").ToList();
        foreach (var c in i1m) Console.WriteLine($"  1p Wep_Mag {c.Kind} {(c.Kind == AntChannelKind.Position ? V(c.Positions[0]) : c.Rotations[0].ToString())}");
        var dl = (stand["Data"] as float[]).Length; int q = Convert.ToInt32(stand["QuatCount"]), v = Convert.ToInt32(stand["Vec3Count"]), k = Convert.ToInt32(stand["NumKeys"]); Console.WriteLine($"data {dl} stride3 {k*(q*4+v*3)} stride4 {k*(q*4+v*4)}"); Console.WriteLine($"stand type {stand.Type} quats {stand["QuatCount"]} vecs {stand["Vec3Count"]} keys {stand["NumKeys"]}; reload {reload.Type}");
    }
}

