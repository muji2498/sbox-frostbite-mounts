using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
using Frostbite.Ebx;
using Frostbite.Resources;
static partial class Program
{
    /// <summary>
    /// zoomcheck {gun ids...} - each zoom clip of a gun's 1p bank, played over IdlePose as the view model does: per frame,
    /// how far the gun (Wep_Root, from the eye) is from where it sits in IdlePose ("i") and in ZoomPose ("z"), in cm.
    /// </summary>
    static void RunZoomCheck(AssetDatabase db, string[] ids)
    {
        var lib = AntLibrary.Load(db, null);
        var rig = new AntRig(Skeleton.FromEbx("x", new EbxReader(db.GetEbxData("animations/skeletons/warsaw1pantske01")).ReadPartition().Root));
        int root = rig.Index["Wep_Root"], cam = rig.Index["CameraJoint"];
        foreach (var id in ids)
        {
            var bank = AntLibrary.LoadBank(db, $"animations/antanimations/gameplay/weapons/{id}/{id}_antstate_chunk");
            AntClip Clip(string name) { var o = bank.Objects.Where(o => o.Name == name + " Anim").OrderBy(o => o.Get("Additive", false)).FirstOrDefault(); try { return o == null ? null : lib.Decode(o); } catch { return null; } }
            var idle = Clip("IdlePose");
            var basePose = rig.LocalAt(idle);
            Vector3 GunAt(AntClip c, int f) { var l = basePose.ToArray(); if (c != null) rig.ApplyLocal(c, f, l); var m = rig.ToModel(l); return m[cam].Inverse().Then(m[root]).ToTransform().Translation; }
            var zoom = Clip("ZoomPose");
            var pi = GunAt(idle, 0);
            var pz = zoom == null ? pi : GunAt(zoom, 0);
            Console.WriteLine($"{id}: idle gun {pi * 100} zoom gun {pz * 100} (zoom additive {zoom?.Additive})");
            foreach (var name in new[] { "zoomInOut", "zoomIn", "ZoomIn", "ZoomOut", "zoomOut", "zoomFire", "ZoomBoltAction" })
            {
                var c = Clip(name);
                if (c == null) continue;
                Console.WriteLine($"  {name,-15} {c.FrameCount}fr@{c.Fps} add {c.Additive}: " + string.Join(" ", Enumerable.Range(0, c.FrameCount).Where(f => f % 2 == 0 || f == c.FrameCount - 1).Select(f => { var p = GunAt(c, f); return $"i{Vector3.DistanceBetween(p, pi) * 100:0.0}/z{Vector3.DistanceBetween(p, pz) * 100:0.0}"; })));
            }
        }
    }
}
