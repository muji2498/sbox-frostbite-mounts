using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
using Frostbite.Ebx;
using Frostbite.Resources;
static partial class Program
{
    /// <summary>gripcheck {gun ids...} - the IK hand joints of each gun's 3p stand pose, relative to Wep_Root (metres, Frostbite axes).</summary>
    static void RunGripCheck(AssetDatabase db, string[] ids)
    {
        var lib = AntLibrary.Load(db, null);
        var rig = new AntRig(Skeleton.FromEbx("w", new EbxReader(db.GetEbxData("animations/skeletons/weapon/weaponske01")).ReadPartition().Root));
        int root = rig.Index["Wep_Root"];
        foreach (var id in ids)
        {
            var bank = AntLibrary.LoadBank(db, $"animations/antanimations/gameplay/weapons/{id}/{id}_3p_antstate_chunk");
            var anim = bank?.Objects.FirstOrDefault(o => o.Name == "IK_NoAddon_StandPose Anim" && !o.Get("Additive", false));
            if (anim == null) { Console.WriteLine($"{id}: no stand pose"); continue; }
            var clip = lib.Decode(anim);
            var m = rig.Sample(clip, 0); var inv = m[root].Inverse();
            string P(string b) { var t = inv.Then(m[rig.Index[b]]); var e = t.ToTransform(); return $"{b} pos {V(t.Position)} animated {clip.Channels.Any(c => c.Name == b)}"; }
            Console.WriteLine($"{id,-8} {P("IK_Joint_RightHand")} | {P("IK_Joint_LeftHand")} | {P("Wep_Trigger")}");
        }
    }
}
