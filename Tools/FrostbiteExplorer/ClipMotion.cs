using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
using Frostbite.Ebx;
using Frostbite.Resources;
static partial class Program
{
    /// <summary>clipmotion {gun id} {3p clip name} - which weapon bones a 3p clip moves relative to Wep_Root, and how far (metres).</summary>
    static void RunClipMotion(AssetDatabase db, string id, string clipName)
    {
        var lib = AntLibrary.Load(db, null);
        var rig = new AntRig(Skeleton.FromEbx("w", new EbxReader(db.GetEbxData("animations/skeletons/weapon/weaponske01")).ReadPartition().Root));
        int root = rig.Index["Wep_Root"];
        var bank = AntLibrary.LoadBank(db, $"animations/antanimations/gameplay/weapons/{id}/{id}_3p_antstate_chunk");
        var anim = bank?.Objects.FirstOrDefault(o => o.Name == clipName + " Anim" && !o.Get("Additive", false));
        if (anim == null) { Console.WriteLine("no clip"); return; }
        var clip = lib.Decode(anim);
        Console.WriteLine($"{clip.FrameCount} frames, channels on weapon bones: {string.Join(", ", clip.Channels.Select(c => c.Name).Where(n => rig.Index.ContainsKey(n)).Distinct())}");
        BonePose[] Rel(int f) { var m = rig.Sample(clip, f); var inv = m[root].Inverse(); return m.Select(p => inv.Then(p)).ToArray(); }
        var first = Rel(0);
        var max = new float[first.Length];
        for (int f = 1; f < clip.FrameCount; f++)
        {
            var p = Rel(f);
            for (int b = 0; b < p.Length; b++) max[b] = Math.Max(max[b], (p[b].Position - first[b].Position).Length);
        }
        for (int b = 0; b < max.Length; b++) if (max[b] > 0.002f) Console.WriteLine($"  {rig.Skeleton.BoneNames[b],-24} moves {max[b]:0.000} m");
    }
}
