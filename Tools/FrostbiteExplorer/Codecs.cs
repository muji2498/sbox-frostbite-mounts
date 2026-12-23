using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    static void RunCodecs(AssetDatabase db)
    {
        var attach = new Regex(@"^(M26|M320|BiPod|Magnifier|IdlePose_|FG_|zoom)", RegexOptions.IgnoreCase);
        var missing = new System.Collections.Generic.Dictionary<string, int>();
        var types = new System.Collections.Generic.Dictionary<string, int>();
        foreach (var ant in db.Ebx.Keys.Where(k => k.StartsWith("animations/antanimations/gameplay/weapons/") && k.EndsWith("_antstate_chunk") && !k.Contains("_3p_")))
        {
            AntBank bank; try { bank = AntLibrary.LoadBank(db, ant); } catch { continue; }
            if (bank == null) continue;
            var anims = bank.Objects.Where(o => o.Type.EndsWith("AnimationAsset")).ToList();
            foreach (var o in anims) types[o.Type] = types.GetValueOrDefault(o.Type) + 1;
            foreach (var o in anims.Where(o => o.Type == "CurveAnimationAsset"))
                Console.WriteLine($"curve {ant.Split('/')[4],-12} {o.Name,-22} blocks [{string.Join(",", (o["KeysBlocks"] as object[]).OfType<AntObject>().Select(b => $"{b["NumChannelGroups"]}g/{b["KeysCount"]}k"))}] groups [{string.Join(",", (o["ChannelGroups"] as object[]).OfType<AntObject>().Select(g => $"{g["NumKeys"]}x{g["NumChannels"]}"))}] offsets {(o["ChannelOffsets"] as ushort[]).Length} values {(o["Values"] as float[]).Length}");
            foreach (var o in anims.Where(o => o.Type == "VbrAnimationAsset" && o.Name.StartsWith("Fire"))) Console.WriteLine($"vbr {ant.Split('/')[4]} {o.Name}");
            foreach (var g in anims.GroupBy(o => Regex.Replace(o.Name ?? "", @"\s*Anim(\[\d+\])?$", "")))
            {
                if (attach.IsMatch(g.Key)) continue;
                if (g.Any(o => o.Type is "DctAnimationAsset" or "FrameAnimationAsset" or "RawAnimationAsset")) continue;
                var key = $"{g.Key} ({string.Join("/", g.Select(o => o.Type.Replace("AnimationAsset", "")).Distinct())})";
                missing[key] = missing.GetValueOrDefault(key) + 1;
            }
        }
        foreach (var kv in types.OrderByDescending(k => k.Value)) Console.WriteLine($"{kv.Value,6} {kv.Key}");
        Console.WriteLine("clips only available in other codecs:");
        foreach (var kv in missing.OrderByDescending(k => k.Value)) Console.WriteLine($"{kv.Value,6} {kv.Key}");
    }
}

