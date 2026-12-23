using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    /// <summary>wepchannels {root/folder} - per 1p clip, the weapon bone channels: how far each moves, and any scale keys.</summary>
    static void RunWepChannels(AssetDatabase db, string path)
    {
        var lib = AntLibrary.Load(db, null);
        var name = path.Split('/').Last();
        var bank = AntLibrary.LoadBank(db, $"animations/antanimations/gameplay/{path}/{name}_antstate_chunk");
        if (bank == null) { Console.WriteLine("no bank"); return; }
        foreach (var o in bank.Objects.Where(o => o.Type.EndsWith("AnimationAsset")))
        {
            AntClip c; try { c = lib.Decode(o); } catch { c = null; }
            if (c == null) { Console.WriteLine($"{o.Name}: not decoded"); continue; }
            Console.WriteLine($"{o.Name} ({c.FrameCount} fr, add {c.Additive})");
            foreach (var ch in c.Channels.Where(ch => !ch.Name.Contains("Finger") && !ch.Name.Contains("Hand") && !ch.Name.Contains("Arm") && !ch.Name.Contains("Spine") && !ch.Name.Contains("Neck") && !ch.Name.Contains("Head") && !ch.Name.Contains("Clavicle") && !ch.Name.Contains("Thumb") && !ch.Name.Contains("Index") && !ch.Name.Contains("Middle") && !ch.Name.Contains("Ring") && !ch.Name.Contains("Pinky")))
            {
                string info = ch.Kind.ToString();
                if (ch.Positions is { Length: > 0 } p)
                {
                    float mx = p.Max(v => (v - p[0]).Length);
                    info += $" first ({p[0].x:0.###},{p[0].y:0.###},{p[0].z:0.###}) moves {mx:0.###}";
                    if (ch.Kind == AntChannelKind.Scale) info += $" min {p.Min(v => v.x):0.###} max {p.Max(v => v.x):0.###} last ({p[^1].x:0.###})";
                }
                Console.WriteLine($"   {ch.Name,-26} {info}");
            }
        }
    }
}
