using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
using Frostbite.Audio;
using Frostbite.Ebx;
using FrostbiteMounts.Bf4;
using FrostbiteMounts.Swbf2;
static partial class Program
{
    /// <summary>sndcheck {outdir} {gun ids...} - render each gun's sounds (as the mount does) to WAVs and list what went in.</summary>
    static void RunSndCheck(AssetDatabase db, string outDir, string[] ids)
    {
        if (Game == "swbf2") { RunSwbf2SndCheck(db, outDir, ids); return; }
        Directory.CreateDirectory(outDir);
        AntLibrary lib = null;
        foreach (var id in ids)
        {
            var bp = Bf4WeaponInfo.FindBlueprints(db).FirstOrDefault(b => b.Split('/')[3].Equals(id, StringComparison.OrdinalIgnoreCase));
            var info = bp == null ? null : Bf4WeaponInfo.Read(db, bp);
            if (info == null) { Console.WriteLine($"{id}: no weapon"); continue; }
            string Name(Guid g) => db.ResolveFileGuid(g, "sound/");
            var fireName = info.FireSound is { } f ? Name(f) : null;
            var others = info.Sounds.Select(Name).Where(n => n != null).ToList();
            Console.WriteLine($"== {id}: fire {fireName}; others {string.Join(", ", others)}");
            if (fireName != null && SoundPatch.Load(db, fireName) is { } patch)
                foreach (var s in patch.Samplers)
                    Console.WriteLine($"   sampler {s.Wave?.Split('/').Last(),-42} var {s.Variation,2} gain {s.Gain:0.###} pitch {s.Pitch:0.###} loop {s.Loop} {(s.WaveIndexParameter != null ? "foley" : "")} trig {s.TriggerParameter:x8}");
            var ws = WeaponSounds.Read(db, fireName, others);
            void Save(string key, PcmAudio a) { if (a == null) { Console.WriteLine($"   {key}: none"); return; } WriteWav(Path.Combine(outDir, $"{id}_{key}.wav"), a); Console.WriteLine($"   {key}: {a.Seconds:0.00}s peak {a.Samples.Max(x => Math.Abs((int)x))}"); }
            Save("fire", ws.Fire); Save("dryfire", ws.DryFire); Save("deploy", ws.Deploy);
            if (info.AntState == null) continue;
            lib ??= AntLibrary.Load(db, null);
            var bank = AntLibrary.LoadBank(db, info.AntState);
            foreach (var clip in new[] { "ReloadClipFull", "ReloadClipEmpty", "Reload", "BoltAction", "Deploy" })
            {
                var anim = bank.Objects.Where(o => o.Type.EndsWith("AnimationAsset") && System.Text.RegularExpressions.Regex.Replace(o.Name ?? "", @"\s*Anim(\[\d+\])?$", "").Equals(clip, StringComparison.OrdinalIgnoreCase)).OrderBy(o => o.Get("Additive", false)).FirstOrDefault();
                if (anim == null) continue;
                var tags = lib.SequenceTags(anim);
                float dur = 0; try { dur = lib.Decode(anim)?.Duration ?? 0; } catch { }
                Console.WriteLine($"   {clip} ({dur:0.00}s): {string.Join(" ", tags.Select(t => $"{t.Tag}@{t.Time:0.00}{(ws.Cue(t.Tag) != null ? "" : "(no sound)")}"))}");
                if (tags.Count > 0 && dur > 0) Save("clip_" + clip, ws.Sequence(tags, dur));
            }
        }
    }

    static void RunSwbf2SndCheck(AssetDatabase db, string outDir, string[] ids)
    {
        var bps = Swbf2WeaponInfo.FindBlueprints(db).ToList();
        bool dumpAll = ids.Length == 0 || ids[0] == "all";
        if (!dumpAll)
        {
            Directory.CreateDirectory(outDir);
            bps = bps.Where(b => ids.Any(id => b.Contains(id, StringComparison.OrdinalIgnoreCase))).ToList();
        }

        int total = 0, withFire = 0, withAim = 0;
        var silent = new List<string>();
        foreach (var bp in bps)
        {
            var info = Swbf2WeaponInfo.Read(db, bp);
            if (info == null) continue;
            var mesh = info.Mesh3p;
            if (mesh.Contains("nomesh") || mesh.Contains("invisible")) continue;
            if (new[] { "grenade", "gadget", "sentry", "concussion", "impact_mesh", "shocktrap", "deathray" }.Any(w => info.Id.Contains(w) || mesh.Contains(w))) continue;
            total++;
            if (info.HipFov > 0 && info.AimFov > 0 && info.AimFov < info.HipFov) withAim++;

            var ws = info.FireSound is null ? null : WeaponSounds.Read(db, info.FireSound, null);
            if (ws?.Fire is { Frames: > 0 } fire)
            {
                withFire++;
                if (!dumpAll)
                {
                    Console.WriteLine($"== {info.Id}: fire {info.FireSound} ({fire.Seconds:0.00}s peak {fire.Samples.Max(x => Math.Abs((int)x))}) fov {info.HipFov:0.#}->{info.AimFov:0.#} dep {info.DeployTime:0.00}s");
                    WriteWav(Path.Combine(outDir, $"{info.Id}_fire.wav"), fire);
                    if (SoundPatch.Load(db, info.FireSound) is { } patch)
                        foreach (var s in patch.Samplers)
                            Console.WriteLine($"   {s.Node.Type,-26} {s.Wave?.Split('/').Last(),-48} gain {s.Gain:0.###} pitch {s.Pitch:0.###}");
                }
            }
            else silent.Add($"{info.Id} ({info.FireSound ?? "no spc"})");
        }

        Console.WriteLine($"SWBF2 handheld guns: {withFire}/{total} rendered fire sound, {withAim}/{total} have ADS zoom");
        if (silent.Count > 0) Console.WriteLine("Silent:\n  " + string.Join("\n  ", silent));
    }

    static void WriteWav(string path, PcmAudio a)
    {
        using var w = new BinaryWriter(File.Create(path));
        int bytes = a.Samples.Length * 2;
        w.Write("RIFF"u8.ToArray()); w.Write(36 + bytes); w.Write("WAVEfmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)a.Channels);
        w.Write(a.SampleRate); w.Write(a.SampleRate * a.Channels * 2); w.Write((short)(a.Channels * 2)); w.Write((short)16);
        w.Write("data"u8.ToArray()); w.Write(bytes); foreach (var s in a.Samples) w.Write(s);
    }
}
