using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
using Frostbite.Ebx;
using Frostbite.Resources;
static partial class Program
{
    /// <summary>Per-frame Wep_Slide travel (cm, from the gun's idle): slidetrace {gun id for idle} {bankEbxOrRes} {clipName prefix or short hex id}</summary>
    static void RunSlideTrace(AssetDatabase db, string gun, string bankName, string clipKey)
    {
        var lib = AntLibrary.Load(db, null);
        var rig = new AntRig(Skeleton.FromEbx("x", new EbxReader(db.GetEbxData("animations/skeletons/warsaw1pantske01")).ReadPartition().Root));
        var gunBank = AntLibrary.LoadBank(db, $"animations/antanimations/gameplay/weapons/{gun}/{gun}_antstate_chunk");
        var idle = lib.Decode(gunBank.Objects.First(o => o.Name == "IdlePose Anim" && !o.Get("Additive", false)));
        var baseLocal = rig.LocalAt(idle);
        AntBank bank = bankName == "-" ? gunBank : db.Res.TryGetValue(bankName, out var r) && bankName.StartsWith("levels/") ? new AntBank(db.GetResData(r)) : AntLibrary.LoadBank(db, bankName);
        bool hex = clipKey.StartsWith("0x");
        int sid = hex ? Convert.ToInt32(clipKey[2..], 16) : 0;
        int slide = rig.Index["Wep_Slide"], root = rig.Index["Wep_Root"];
        var rest = baseLocal.ToArray(); var rm = rig.ToModel(rest); var restSlide = rm[root].Inverse().Then(rm[slide]).ToTransform().Translation;
        foreach (var o in bank.Objects.Where(o => o.Type.EndsWith("AnimationAsset") && (hex ? BitConverter.ToInt32(o.Guid.ToByteArray(), 0) == sid && o.Guid.ToByteArray().Skip(4).All(x => x == 0) : (o.Name ?? "").StartsWith(clipKey))))
        {
            AntClip clip; try { clip = lib.Decode(o); } catch (Exception e) { Console.WriteLine($"{o.Name}: {e.Message}"); continue; }
            if (clip == null) { Console.WriteLine($"{o.Name}: no decode"); continue; }
            Console.WriteLine($"{o.Name} {o.Type} add {clip.Additive} {clip.FrameCount}fr {clip.Fps}fps ch {clip.Channels.Count} wep [{string.Join(",", clip.Channels.Select(c => c.Name).Where(n => n.StartsWith("Wep_")).Distinct().Take(10))}]");
            for (int f = 0; f < clip.FrameCount; f++)
            {
                var local = baseLocal.ToArray();
                rig.ApplyLocal(clip, f, local);
                var m = rig.ToModel(local);
                var p = m[root].Inverse().Then(m[slide]).ToTransform().Translation;
                Console.Write($"{f}:{Vector3.DistanceBetween(p, restSlide) * 100:0.0} ");
            }
            Console.WriteLine();
        }
    }
}
