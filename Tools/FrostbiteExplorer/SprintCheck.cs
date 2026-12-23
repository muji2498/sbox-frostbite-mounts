using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
using Frostbite.Ebx;
using Frostbite.Resources;
static partial class Program
{
    /// <summary>sprintcheck {gun ids...} - the sprint loops the graph gives each gun (as ViewModelLoader.AddGameSprint) and how far they move the gun.</summary>
    static void RunSprintCheck(AssetDatabase db, string[] ids)
    {
        var lib = AntLibrary.Load(db, null);
        var rig = new AntRig(Skeleton.FromEbx("x", new EbxReader(db.GetEbxData("animations/skeletons/warsaw1pantske01")).ReadPartition().Root));
        int root = rig.Index["Wep_Root"], cam = rig.Index["CameraJoint"];
        foreach (var id in ids)
        {
            var bank = AntLibrary.LoadBank(db, $"animations/antanimations/gameplay/weapons/{id}/{id}_antstate_chunk");
            var pose = lib.Decode(bank.Objects.First(o => o.Name == "SprintPose Anim" && !o.Get("Additive", false)));
            var loops = lib.SprintControllers(lib.WeaponAssetFor(bank)).Select(c => (c, a: lib.AnimationFor(c, bank))).Where(x => x.a != null).Select(x => lib.Decode(x.a, x.c)).Where(l => l is { Additive: true, FrameCount: > 1 }).ToList();
            var stack = loops[^1];
            for (int i = loops.Count - 2; i >= 0; i--) stack = AntClip.Layered(loops[i].Name, loops[i], stack, stack.FrameCount);
            int frames = loops.Min(l => l.FrameCount);
            var sprint = AntClip.Layered("SprintPose", pose, stack, frames);
            var basePose = rig.LocalAt(pose);
            Vector3 GunAt(int f) { var l = basePose.ToArray(); rig.ApplyLocal(sprint, f, l); var m = rig.ToModel(l); return m[cam].Inverse().Then(m[root]).ToTransform().Translation; }
            var p0 = GunAt(0);
            Console.WriteLine($"{id,-8} {string.Join(" + ", loops.Select(l => $"{l.Name}({l.FrameCount}fr@{l.Fps})"))}: gun offset by frame (cm): " + string.Join(" ", Enumerable.Range(0, frames).Where(f => f % 3 == 0).Select(f => $"{Vector3.DistanceBetween(GunAt(f), p0) * 100:0.0}")));
        }
    }
}
