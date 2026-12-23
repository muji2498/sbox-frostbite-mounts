using System;
using System.IO;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    // decode clips of a weapon bank: antclip <antstate ebx> [anim filter]
    static void RunAntClip(AssetDatabase db, string antState, string filter)
    {
        var lib = AntLibrary.Load(db, Console.WriteLine);
        Console.WriteLine($"map {lib.Set.GuidMap.Count}, objects {lib.Set.Objects.Count}");
        foreach (var sk in lib.Skeletons) Console.WriteLine($"  skeleton {sk.Name} joints {(sk["Joints"] as object[])?.Length}");
        var bank = AntLibrary.LoadBank(db, antState);
        foreach (var anim in bank.Objects.Where(o => o.Type.EndsWith("AnimationAsset") && (filter == null || o.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))))
        {
            var cc = lib.ClipFor(anim);
            var chans = lib.Channels(anim);
            AntClip clip = null; string err = null;
            try { clip = lib.Decode(anim); } catch (Exception e) { err = e.Message; }
            Console.WriteLine($"{anim.Type,-20} {anim.Name,-32} clip {(cc?.Name ?? "-"),-26} chans {chans?.Count ?? -1,4} keys {clip?.KeyTimes.Length ?? 0,4} frames {clip?.FrameCount ?? 0,4} fps {clip?.Fps ?? 0} {err}");
            if (filter == null || clip == null) continue;
            if (anim.Type == "DctAnimationAsset")
                Console.WriteLine($"   quats {anim["NumQuats"]} vec3 {anim["NumVec3"]} fvec {anim["NumFloatVec"]} keys {anim["NumKeys"]} desc {(anim["DofTableDescBytes"] as byte[])?.Length} widths {(anim["BitsPerSubblock"] as ushort[])?.Length} data {(anim["Data"] as byte[])?.Length} mb {anim["QuantizeMultBlock"]} ms {anim["QuantizeMultSubblock"]} ca {anim["CatchAllBitCount"]}");
            foreach (var ch in clip.Channels.Take(40))
            {
                string v0 = ch.Kind == AntChannelKind.Rotation ? Q(ch.Rotations[0]) : V(ch.Positions[0]);
                string vm = ch.Kind == AntChannelKind.Rotation ? Q(ch.Rotations[ch.Rotations.Length / 2]) : V(ch.Positions[ch.Positions.Length / 2]);
                Console.WriteLine($"   {ch.Kind,-8} {ch.Name,-28} k0 {v0}  mid {vm}");
            }
        }
    }
    static string Q(Rotation q) => $"({q.x:0.000} {q.y:0.000} {q.z:0.000} {q.w:0.000})";
    static string V(Vector3 v) => $"({v.x:0.000} {v.y:0.000} {v.z:0.000})";
}
