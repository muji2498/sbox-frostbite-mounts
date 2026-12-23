using System;
using System.Collections;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    // A digest of every object in the animation set and every clip it decodes, to compare two builds: antdigest [max clips]
    static void RunAntDigest(AssetDatabase db, int maxClips)
    {
        var lib = AntLibrary.Load(db, _ => { });
        using var objects = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(IncrementalHash h, string s) => h.AppendData(Encoding.UTF8.GetBytes(s));
        void Value(IncrementalHash h, object v)
        {
            switch (v)
            {
                case null: Add(h, "null;"); break;
                case byte[] b: h.AppendData(b); Add(h, ";"); break;
                case string s: Add(h, s + ";"); break;
                case AntObject o: Add(h, $"obj {o.Type} {o.Name} {o.Guid}{{"); foreach (var kv in o.Fields.OrderBy(k => k.Key, StringComparer.Ordinal)) { Add(h, kv.Key + "="); Value(h, kv.Value); } Add(h, "}"); break;
                case IEnumerable e: Add(h, "["); foreach (var x in e) Value(h, x); Add(h, "]"); break;
                default: Add(h, Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) + ";"); break;
            }
        }
        foreach (var o in lib.Set.Objects) Value(objects, o);
        Console.WriteLine($"objects {lib.Set.Objects.Count} guidmap {lib.Set.GuidMap.Count} digest {Convert.ToHexString(objects.GetHashAndReset())[..16]}");

        using var clips = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        int decoded = 0, failed = 0;
        var banks = db.Ebx.Keys.Where(k => k.StartsWith("animations/antanimations/", StringComparison.OrdinalIgnoreCase) && k.EndsWith("_antstate_chunk", StringComparison.OrdinalIgnoreCase)
            && (k.Contains("weapon", StringComparison.OrdinalIgnoreCase) || k.Contains("/1p", StringComparison.OrdinalIgnoreCase))).OrderBy(k => k, StringComparer.Ordinal).Take(maxClips).ToList();
        int bankObjects = 0;
        var anims = new System.Collections.Generic.List<AntObject>();
        foreach (var name in banks)
        {
            AntBank bank;
            try { bank = AntLibrary.LoadBank(db, name); } catch (Exception e) { Add(clips, "bank err " + e.Message); continue; }
            if (bank == null) continue;
            bankObjects += bank.Objects.Count;
            foreach (var o in bank.Objects) Value(objects, o);
            anims.AddRange(bank.Objects.Where(o => o.Type.EndsWith("AnimationAsset")));
        }
        Console.WriteLine($"banks {banks.Count} objects {bankObjects} digest {Convert.ToHexString(objects.GetHashAndReset())[..16]}");
        foreach (var anim in anims)
        {
            AntClip clip;
            try { clip = lib.Decode(anim); } catch (Exception e) { failed++; Add(clips, "err " + e.Message); continue; }
            if (clip == null) { Add(clips, "null"); continue; }
            decoded++;
            Add(clips, $"{clip.Name} {clip.Fps} {clip.FrameCount}");
            foreach (var ch in clip.Channels)
            {
                Add(clips, $"{ch.Name} {ch.Kind}");
                if (ch.Rotations != null) foreach (var q in ch.Rotations) Add(clips, $"{q.x:R},{q.y:R},{q.z:R},{q.w:R}");
                if (ch.Positions != null) foreach (var p in ch.Positions) Add(clips, $"{p.x:R},{p.y:R},{p.z:R}");
            }
        }
        Console.WriteLine($"clips decoded {decoded} failed {failed} digest {Convert.ToHexString(clips.GetHashAndReset())[..16]}");
    }
}
