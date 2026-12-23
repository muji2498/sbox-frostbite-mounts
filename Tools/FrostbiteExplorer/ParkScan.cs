using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
using FrostbiteMounts.Bf4;
static partial class Program
{
    /// <summary>parkscan - per BF4 weapon, weapon bones the empty reload starts far from where the idle pose holds them.</summary>
    static void RunParkScan(AssetDatabase db)
    {
        var lib = AntLibrary.Load(db, null);
        foreach (var bp in Bf4WeaponInfo.FindBlueprints(db))
        {
            Bf4WeaponInfo w; try { w = Bf4WeaponInfo.Read(db, bp); } catch { continue; }
            if (w?.AntState == null) continue;
            var bank = AntLibrary.LoadBank(db, w.AntState);
            if (bank == null) continue;
            AntClip Get(string n) { var o = bank.Objects.FirstOrDefault(o => o.Type.EndsWith("AnimationAsset") && o.Name.StartsWith(n + " ") || o.Name == n); try { return o == null ? null : lib.Decode(o); } catch { return null; } }
            var idle = Get("IdlePose");
            var empty = Get("ReloadClipEmpty") ?? Get("ReloadEmpty");
            if (idle == null || empty == null) { Console.WriteLine($"{w.Id,-14} (idle {idle != null}, empty {empty != null})"); continue; }
            var hits = empty.Channels.Where(c => c.Name.StartsWith("Wep_") && c.Positions is { Length: > 0 })
                .Select(c => (c, home: idle.Channels.FirstOrDefault(i => i.Name == c.Name && i.Kind == c.Kind)?.Positions?.FirstOrDefault()))
                .Where(x => x.home is { } h && (x.c.Positions[0] - h).Length > 0.3f)
                .Select(x => $"{x.c.Name} {(x.c.Positions[0] - x.home.Value).Length:0.##}m");
            var list = string.Join(", ", hits);
            if (list.Length > 0) Console.WriteLine($"{w.Id,-14} {list}");
        }
    }
}
