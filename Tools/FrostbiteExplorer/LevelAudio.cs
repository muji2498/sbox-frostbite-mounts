using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;

static partial class Program
{
    /// <summary>levelaudio {partition} - a level layer's object types, and the fields of those naming sounds (resolved).</summary>
    static void RunLevelAudio(AssetDatabase db, string name, string type = null, int count = 3)
    {
        var p = db.GetPartition(name);
        foreach (var g in p.Objects.GroupBy(o => o.Type).OrderByDescending(g => g.Count()))
            Console.WriteLine($"{g.Count(),5} {g.Key}");
        string Show(object v) => v switch
        {
            EbxPointer { External: { } e } => $"-> {db.ResolveFileGuid(e.FileGuid, "") ?? e.FileGuid.ToString()}",
            EbxPointer { Internal: { } i } => $"-> local {i.Type}",
            List<object> l => $"list[{l.Count}]" + (l.Count > 0 ? " " + string.Join(", ", l.Take(4).Select(Show)) : ""),
            EbxObject o => $"{{{o.Type}: {string.Join("; ", o.Fields.Select(f => $"{f.Key}={Show(f.Value)}"))}}}",
            _ => v?.ToString(),
        };
        int shown = 0;
        foreach (var o in p.Objects.Where(o => type is null ? o.Type.Contains("Sound") || o.Type.Contains("Ambien") || o.Type.Contains("Audio") : o.Type == type))
        {
            if (shown++ >= (type is null ? 40 : count)) break;
            Console.WriteLine($"--- {o.Type}");
            foreach (var f in o.Fields)
                Console.WriteLine($"    {f.Key} = {Show(f.Value)}");
        }
    }
}

static partial class Program
{
    /// <summary>connscan {prefix} - partitions under prefix with connections at their root, and which other files those point into.</summary>
    static void RunConnScan(AssetDatabase db, string prefix)
    {
        foreach (var k in db.Ebx.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).OrderBy(k => k))
        {
            EbxPartition p; try { p = db.GetPartition(k); } catch { continue; }
            var root = p.Root; if (root is null) continue;
            int links = root.GetArray("LinkConnections").Count, props = root.GetArray("PropertyConnections").Count, events = root.GetArray("EventConnections").Count;
            if (links + props + events == 0) continue;
            var files = new Dictionary<string, int>();
            foreach (var c in root.GetArray("LinkConnections").Concat(root.GetArray("PropertyConnections")).Concat(root.GetArray("EventConnections")).OfType<EbxObject>())
                foreach (var f in new[] { "Source", "Target" })
                    if (c[f] is EbxPointer { External: { } e }) { var n = db.ResolveFileGuid(e.FileGuid, "") ?? "?"; files[n] = files.GetValueOrDefault(n) + 1; }
                    else if (c[f] is EbxPointer { Internal: { } i }) { var n = "local " + i.Type; files[n] = files.GetValueOrDefault(n) + 1; }
            Console.WriteLine($"{k} [{root.Type}] links {links} props {props} events {events}");
            foreach (var kv in files.OrderByDescending(kv => kv.Value).Take(8)) Console.WriteLine($"    {kv.Value,4} {kv.Key}");
        }
    }
}

static partial class Program
{
    /// <summary>conndump {subworld} {file filter} - connections touching objects in files matching the filter, with the objects' types.</summary>
    static void RunConnDump(AssetDatabase db, string name, string filter)
    {
        var root = db.GetPartition(name).Root;
        var cache = new Dictionary<Guid, EbxPartition>();
        string Describe(object v)
        {
            if (v is EbxPointer { Internal: { } i }) return "local " + i.Type;
            if (v is not EbxPointer { External: { } e }) return v?.ToString();
            var file = db.ResolveFileGuid(e.FileGuid, "") ?? "?";
            if (!cache.TryGetValue(e.FileGuid, out var p)) cache[e.FileGuid] = p = file == "?" ? null : db.GetPartition(file);
            var o = p?.Objects.FirstOrDefault(x => x.InstanceGuid == e.ClassGuid);
            return $"{file.Split('/').Last()}:{o?.Type ?? e.ClassGuid.ToString()}";
        }
        foreach (var kind in new[] { "LinkConnections", "PropertyConnections", "EventConnections" })
            foreach (var c in root.GetArray(kind).OfType<EbxObject>())
            {
                var s = Describe(c["Source"]); var t = Describe(c["Target"]);
                if (!(s.Contains(filter) || t.Contains(filter))) continue;
                var extra = string.Join(" ", c.Fields.Where(f => f.Key is not ("Source" or "Target")).Select(f => $"{f.Key}={(f.Value is EbxObject eo ? string.Join(",", eo.Fields.Select(x => $"{x.Key}:{x.Value}")) : f.Value)}"));
                Console.WriteLine($"{kind[..4]} {s} -> {t}  {extra}");
            }
    }
}

static partial class Program
{
    /// <summary>patchwaves {spc or patch...} - a sound patch's samplers and their waves.</summary>
    static void RunPatchWaves(AssetDatabase db, string[] names)
    {
        foreach (var name in names)
        {
            var patch = Frostbite.Audio.SoundPatch.Load(db, name);
            Console.WriteLine($"{name}: {(patch is null ? "unreadable" : $"patch {patch.PatchName}, {patch.Samplers.Count} samplers")}");
            if (patch is null) continue;
            foreach (var s in patch.Samplers)
            {
                var wave = Frostbite.Audio.SoundWave.Load(db, s.Wave);
                var v = wave is not null && s.Variation < wave.Variations.Count ? wave.Variations[s.Variation] : null;
                var pcm = wave?.Segment(s.Variation, 0);
                Console.WriteLine($"   {s.Wave} var {s.Variation}/{wave?.Variations.Count} gain {s.Gain:0.00} loop {s.Loop} trigger {s.TriggerParameter?.ToString("X8") ?? "-"} | segs {v?.SegmentCount} loop {v?.FirstLoop}-{v?.LastLoop} | seg0 {(pcm is null ? "undecoded" : $"{pcm.Channels}ch {pcm.Seconds:0.0}s")}");
            }
        }
    }
}
