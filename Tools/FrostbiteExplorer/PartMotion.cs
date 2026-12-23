using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
using Frostbite.Ebx;
using Frostbite.Resources;
static partial class Program
{
    // how far each Wep_* bone travels (relative to Wep_Root) over each clip of a gun: partmotion <id>
    static void RunPartMotion(AssetDatabase db, string id)
    {
        var lib = AntLibrary.Load(db, null);
        var rig = new AntRig(Skeleton.FromEbx("x", new EbxReader(db.GetEbxData("animations/skeletons/warsaw1pantske01")).ReadPartition().Root));
        var bank = AntLibrary.LoadBank(db, $"animations/antanimations/gameplay/weapons/{id}/{id}_antstate_chunk");
        var idle = lib.Decode(bank.Objects.First(o => o.Name == "IdlePose Anim" && !o.Get("Additive", false)));
        var baseLocal = rig.LocalAt(idle);
        int root = rig.Index["Wep_Root"];
        var bones = rig.Skeleton.BoneNames.Select((n, i) => (n, i)).Where(x => x.n.StartsWith("Wep_") && x.n != "Wep_Root").ToList();
        foreach (var o in bank.Objects.Where(o => o.Type.EndsWith("AnimationAsset")))
        {
            AntClip c; try { c = lib.Decode(o); } catch { c = null; }
            if (c == null) { Console.WriteLine($"{o.Name,-28} {o.Type} not decoded"); continue; }
            var first = Rel(rig.ToModel(Apply(rig, c, 0, baseLocal)));
            var travel = new float[bones.Count];
            for (int f = 0; f < c.FrameCount; f++)
            {
                var m = Rel(rig.ToModel(Apply(rig, c, f, baseLocal)));
                for (int k = 0; k < bones.Count; k++) travel[k] = Math.Max(travel[k], Vector3.DistanceBetween(m[bones[k].i].Position, first[bones[k].i].Position));
            }
            var moving = bones.Select((b, k) => (b.n, d: travel[k])).Where(x => x.d > 0.005f).OrderByDescending(x => x.d).Take(6);
            Console.WriteLine($"{o.Name,-28} add {c.Additive,-5} {c.FrameCount,4}fr  {string.Join(", ", moving.Select(x => $"{x.n} {x.d * 100:0.0}cm"))}");

            BonePose[] Rel(BonePose[] m) { var inv = m[root].Inverse(); return m.Select(p => inv.Then(p)).ToArray(); }
        }
    }

    static BonePose[] Apply(AntRig rig, AntClip c, int f, BonePose[] baseLocal)
    {
        var l = baseLocal.ToArray(); rig.ApplyLocal(c, f, l); return l;
    }
}
