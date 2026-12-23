using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
using Frostbite.Ebx;
using Frostbite.Resources;
static partial class Program
{
    // rig sanity: where the camera, hands and weapon sit in the idle pose, and what clips a weapon bank has
    static void RunConvention(AssetDatabase db)
    {
        var lib = AntLibrary.Load(db, null);
        var sk = Skeleton.FromEbx("x", new EbxReader(db.GetEbxData("animations/skeletons/warsaw1pantske01")).ReadPartition().Root);
        var rig = new AntRig(sk);
        var bank = AntLibrary.LoadBank(db, "animations/antanimations/gameplay/weapons/ak12/ak12_antstate_chunk");
        foreach (var o in bank.Objects.Where(o => o.Type.EndsWith("AnimationAsset")))
        {
            var c = lib.Decode(o);
            Console.WriteLine($"{o.Type,-22} {o.Name,-34} {(c == null ? "-" : $"{c.FrameCount} fr @{c.Fps} add {c.Additive} ch {c.Channels.Count}")}");
        }
        var idle = lib.Decode(bank.Objects.First(o => o.Name == "IdlePose Anim"));
        var pose = rig.Sample(idle, 0);
        foreach (var name in new[] { "Reference", "CameraBase", "CameraJoint", "SpineX", "RightHand", "LeftHand", "Wep_Root", "Wep_Mag", "Wep_Trigger", "Wep_Aim" })
        {
            if (!rig.Index.TryGetValue(name, out var b)) { Console.WriteLine("no " + name); continue; }
            var t = pose[b].ToTransform();
            Console.WriteLine($"{name,-12} pos {V(t.Translation)} fwd {V(t.Forward)} up {V(t.Up)}   bind {V(rig.BindModel[b].Position)}");
        }
    }
}
