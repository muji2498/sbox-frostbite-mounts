using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    /// <summary>soundcodecs {prefix} - codec / channel / rate tally over SoundWaveAssets under a folder.</summary>
    static void RunSoundCodecs(AssetDatabase db, string prefix)
    {
        var tally = new Dictionary<string, int>();
        var examples = new Dictionary<string, string>();
        int n = 0;
        foreach (var name in db.Ebx.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
        {
            EbxPartition part; try { part = db.GetPartition(name); } catch { continue; }
            var root = part?.Root;
            if (root == null || root.Type != "SoundWaveAsset") continue;
            var chunks = root.GetArray("Chunks").OfType<EbxObject>().ToList();
            var segs = root.GetArray("Segments").OfType<EbxObject>().ToList();
            if (chunks.Count == 0) continue;
            byte[] data; try { data = db.GetChunkData((Guid)chunks[0]["ChunkId"]); } catch { data = null; }
            string key;
            if (data == null || data.Length < 8) key = "no data";
            else
            {
                int off = segs.Count > 0 ? (int)Convert.ToUInt32(segs[0]["SamplesOffset"]) : 0;
                if (off + 8 > data.Length) off = 0;
                uint h1 = (uint)(data[off + 4] << 24 | data[off + 5] << 16 | data[off + 6] << 8 | data[off + 7]);
                key = data[off] == 0x48 ? $"codec {(h1 >> 24) & 0xF} v{h1 >> 28} ch{((h1 >> 18) & 0x3F) + 1} {h1 & 0x3FFFF}Hz" : $"block {data[off]:x2}";
            }
            tally[key] = tally.GetValueOrDefault(key) + 1;
            examples.TryAdd(key, name);
            n++;
        }
        Console.WriteLine($"{n} waves");
        foreach (var kv in tally.OrderByDescending(k => k.Value)) Console.WriteLine($"{kv.Value,6} {kv.Key,-30} e.g. {examples[kv.Key]}");
    }
}
