using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    /// <summary>peekhints [controllers...] - decodes the 1P peek hint clips: additive or not, frames, and how far each channel moves.</summary>
    static void RunPeekHints(AssetDatabase db, string[] names)
    {
        var lib = AntLibrary.Load(db, null);
        if (names.Length == 0) names = new[] { "Crouch_PeekHintLeft", "Crouch_PeekHintRight", "Crouch_PeekHintOver", "GunDownPose", "Into_GunDownPose" };
        foreach (var name in names)
        {
            var controller = lib.Named(name);
            var anim = lib.AnimationFor(controller, null);
            AntClip clip = null; string err = "";
            try { if (anim is not null) clip = lib.Decode(anim, controller); } catch (Exception e) { err = e.Message; }
            Console.WriteLine($"{name}: controller {controller?.Type} anim {anim?.Name ?? "-"} {err} additive {clip?.Additive} frames {clip?.FrameCount} fps {clip?.Fps} channels {clip?.Channels.Count}");
            if (clip is null) continue;
            foreach (var ch in clip.Channels.Where(c => c.Name is "Wep_Root" or "CameraJoint" or "Spine2" or "Spine1" or "Spine" or "RightHand" or "LeftHand" || c.Name.StartsWith("Wep_Root")))
            {
                string Rot(int f) => ch.Rotations is { Length: > 0 } r ? $"{r[Math.Min(f, r.Length - 1)]}" : "";
                string Pos(int f) => ch.Positions is { Length: > 0 } p ? $"{p[Math.Min(f, p.Length - 1)]}" : "";
                int n = clip.FrameCount;
                Console.WriteLine($"   {ch.Name} {ch.Kind}: " + string.Join(" | ", new[] { 0, n / 4, n / 2, 3 * n / 4, n - 1 }.Select(f => $"f{f} {Rot(f)}{Pos(f)}")));
            }
        }
    }
}
