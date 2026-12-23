using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    // A SWBF2 raw clip's index tables beside its DOFs: antraw <banks,comma> <controller>
    static void RunAntRaw(AssetDatabase db, string banks, string controller)
    {
        var lib = new Ant2Library(banks.Split(',').Select(n => new AntBank(db.GetResData(db.Res[n]))));
        var ctrl = lib.Named(controller, "ClipControllerAsset");
        var anim = lib.Find(ctrl?["Anim"]);
        if (anim is null) { Console.WriteLine("not found"); return; }
        foreach (var kv in anim.Fields.Where(kv => kv.Value is not Array)) Console.WriteLine($"{kv.Key} = {kv.Value}");
        var ids = lib.Find(anim["ChannelToDofAsset"])?["DofIds"] as uint[] ?? Array.Empty<uint>();
        var names = lib.DofNames();
        var map = anim["MappingIndices"] as ushort[] ?? Array.Empty<ushort>();
        var chan = anim["ChannelIndices"] as ushort[] ?? Array.Empty<ushort>();
        var times = anim["KeyTimes"] as short[];
        Console.WriteLine("KeyTimes " + (times is null ? "-" : string.Join(" ", times)));
        var data = anim["Data"] as float[] ?? Array.Empty<float>();
        var cdata = anim["ConstData"] as float[] ?? Array.Empty<float>();
        Console.WriteLine("Data[0..24] " + string.Join(" ", data.Take(24).Select(f => f.ToString("0.###"))));
        Console.WriteLine("ConstData[0..24] " + string.Join(" ", cdata.Take(24).Select(f => f.ToString("0.###"))));
        int q = Convert.ToInt32(anim["QuatCount"]), v = Convert.ToInt32(anim["Vec3Count"]), fl = Convert.ToInt32(anim["FloatCount"]), keys = Convert.ToInt32(anim["NumKeys"]);
        Console.WriteLine($"Data {data.Length} = keys {keys} x stride {q * 4 + v * 4 + fl}? {keys * (q * 4 + v * 4 + fl)}; ConstData {cdata.Length}; map max {(map.Length > 0 ? map.Max() : 0)} chan max {(chan.Length > 0 ? chan.Max() : 0)}");
        var watch = Environment.GetEnvironmentVariable("ANT_WATCH");
        for (int i = 0; watch != null && i < ids.Length; i++)
        {
            if (!names.TryGetValue(ids[i], out var nn) || nn.Item1 != watch || nn.Item2 != AntChannelKind.Rotation) continue;
            int at = chan[i];
            Console.WriteLine($"{watch} storage {at}");
            for (int k = 0; k < keys && at < q; k++) { int o = k * (q * 4 + v * 4 + fl) + at * 4; Console.WriteLine($"   key {k}: {data[o]:0.000} {data[o + 1]:0.000} {data[o + 2]:0.000} {data[o + 3]:0.000}"); }
        }
        for (int i = 0; i < Math.Max(ids.Length, map.Length); i++)
        {
            var n = i < ids.Length && names.TryGetValue(ids[i], out var x) ? $"{x.Item1} {x.Item2}" : "?";
            Console.WriteLine($"{i,4} dof {(i < ids.Length ? ids[i] : 0),11} {n,-34} map {(i < map.Length ? map[i] : -1),4} chan {(i < chan.Length ? chan[i] : -1),4}");
        }
    }
}
static partial class Program
{
    // How far a weapon's clips move its own parts against Wep_Root: antparts <banks,comma> <weapon blueprint> [chooser word]
    static void RunAntParts(AssetDatabase db, string banks, string weapon, string word)
    {
        var lib = new Ant2Library(banks.Split(',').Select(n => new AntBank(db.GetResData(db.Res[n]))));
        var swd = db.GetPartition(weapon)?.Objects.FirstOrDefault(o => o.Type == "SoldierWeaponData");
        Guid key = Guid.Empty;
        foreach (var st in swd.GetArray("WeaponStates").OfType<Frostbite.Ebx.EbxObject>())
            if (st["Weapon"] is Frostbite.Ebx.EbxObject r && r["AssetGuid"] is Guid g) { key = g; break; }
        var ske = Frostbite.Resources.Skeleton.FromEbx("characters/rigs/weapon/weaponske01", db.GetPartition("characters/rigs/weapon/weaponske01").Root);
        var rig = new AntRig(ske);
        foreach (var (chooser, ctrls) in lib.WeaponClips(key).OrderBy(k => k.Key))
        {
            if (!chooser.StartsWith("3P.") && !chooser.StartsWith("AI.")) continue;
            if (word != null && !chooser.Contains(word, StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var c in ctrls.Distinct().Take(3))
            {
                AntClip clip; try { clip = lib.Decode(c); } catch { continue; }
                if (clip is null) continue;
                var parts = clip.Channels.Where(x => x.Name.StartsWith("Wep_") && x.Name is not ("Wep_Root" or "Wep_Aim")).Select(x => x.Name).Distinct().ToList();
                float most = 0; string which = "";
                foreach (var ch in clip.Channels.Where(x => parts.Contains(x.Name)))
                {
                    if (ch.Rotations is { Length: > 1 }) for (int k = 1; k < ch.Rotations.Length; k++) { var a = ch.Rotations[0]; var b = ch.Rotations[k]; float d = MathF.Abs(a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w); float ang = 2 * MathF.Acos(MathF.Min(1, d)) * 57.3f; if (ang > most) { most = ang; which = ch.Name + ".q"; } }
                    if (ch.Positions is { Length: > 1 }) for (int k = 1; k < ch.Positions.Length; k++) { float m = (ch.Positions[k] - ch.Positions[0]).Length * 100; if (m > most) { most = m; which = ch.Name + ".t cm"; } }
                }
                if (chooser.Contains("Assembler"))
                {
                    var bind = rig.LocalAt(clip);
                    var local = rig.BindModel.Select((m, i) => ske.Parents[i] >= 0 ? rig.BindModel[ske.Parents[i]].Inverse().Then(m) : m).ToArray();
                    foreach (var ch in clip.Channels.Where(x => rig.Index.ContainsKey(x.Name)))
                    {
                        int b = rig.Index[ch.Name];
                        string d = ch.Rotations != null ? $"q {Q(ch.Rotations[0])} bind {Q(local[b].Rotation)}" : $"t {V(ch.Positions[0])} bind {V(local[b].Position)}";
                        Console.WriteLine($"   {ch.Name,-16} {d}");
                    }
                }
                Console.WriteLine($"{chooser,-48} {c.Name,-44} frames {clip.FrameCount,4} additive {clip.Additive,-5} parts [{string.Join(" ", parts.Take(8))}] most {most:F1} {which}");
            }
        }
    }
}
