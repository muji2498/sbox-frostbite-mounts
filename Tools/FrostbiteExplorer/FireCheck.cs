using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
using Frostbite.Ebx;
using Frostbite.Resources;
static partial class Program
{
    /// <summary>The Fire the view model builds (same steps as ViewModelLoader.AddGameFire): firecheck {gun ids...}</summary>
    static void RunFireCheck(AssetDatabase db, string[] ids)
    {
        var lib = AntLibrary.Load(db, null);
        var rig = new AntRig(Skeleton.FromEbx("x", new EbxReader(db.GetEbxData("animations/skeletons/warsaw1pantske01")).ReadPartition().Root));
        int slide = rig.Index["Wep_Slide"], root = rig.Index["Wep_Root"];
        foreach (var id in ids)
        {
            var bank = AntLibrary.LoadBank(db, $"animations/antanimations/gameplay/weapons/{id}/{id}_antstate_chunk");
            var idle = lib.Decode(bank.Objects.First(o => o.Name == "IdlePose Anim" && !o.Get("Additive", false)));
            var baseLocal = rig.LocalAt(idle);
            Vector3 S(BonePose[] l) { var m = rig.ToModel(l); return m[root].Inverse().Then(m[slide]).ToTransform().Translation; }
            var rest = S(baseLocal);

            var weapon = lib.WeaponAssetFor(bank);
            AntClip fire = null; string from = "-";
            foreach (var c in lib.FireControllers(weapon))
            {
                var anim = lib.AnimationFor(c, bank);
                AntClip clip = null; try { if (anim != null) clip = lib.Decode(anim, c); } catch { }
                if (clip == null || clip.Channels.Count == 0) continue;
                fire = clip.Additive ? AntClip.Layered("Fire", null, clip, Math.Abs(ShotFramesCheck(rig, clip, baseLocal)) + 1) : clip;
                from = c.Name + (clip.Additive ? " (loop)" : "");
                break;
            }
            Console.Write($"{id,-11} {weapon?.Name,-14} {from,-28} ");
            if (fire == null) { Console.WriteLine("no fire"); continue; }
            Console.Write($"{fire.FrameCount,3}fr bolt: ");
            for (int f = 0; f < Math.Min(8, fire.FrameCount); f++) { var l = baseLocal.ToArray(); rig.ApplyLocal(fire, f, l); Console.Write($"{Vector3.DistanceBetween(S(l), rest) * 100:0.0} "); }
            Console.WriteLine();
        }
    }

    static int ShotFramesCheck(AntRig rig, AntClip loop, BonePose[] baseLocal)
    {
        int root = rig.Index["Wep_Root"];
        var parts = Enumerable.Range(0, rig.Skeleton.BoneCount).Where(b => b != root && rig.Skeleton.BoneNames[b].StartsWith("Wep_")).ToArray();
        Vector3[] At(int f) { var l = baseLocal.ToArray(); rig.ApplyLocal(loop, f, l); var m = rig.ToModel(l); var inv = m[root].Inverse(); return parts.Select(b => inv.Then(m[b]).ToTransform().Translation).ToArray(); }
        var home = At(0); bool away = false;
        for (int f = 1; f <= Math.Min(12, loop.FrameCount - 1); f++)
        {
            var p = At(f); float d = 0; for (int i = 0; i < p.Length; i++) d = MathF.Max(d, Vector3.DistanceBetween(p[i], home[i]));
            if (d > 0.005f) away = true; else if (away && d < 0.001f) return f;
        }
        return -3; // by rate of fire (600 rpm here)
    }
}