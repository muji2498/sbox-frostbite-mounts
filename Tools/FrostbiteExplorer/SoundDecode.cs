using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Audio;
using Frostbite.Ebx;

static partial class Program
{
    /// <summary>
    /// sounddecode {prefix} [count] - decode every segment of some waves under a folder, spread over it: by codec, how many can't be read,
    /// differ in length from their header, hold clipped samples or are silent.
    /// </summary>
    static void RunSoundDecode(AssetDatabase db, string prefix, int count)
    {
        var names = db.Ebx.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
        var tallies = new SortedDictionary<int, Tally>();
        int step = Math.Max(1, names.Count / Math.Max(1, count)), waves = 0;
        for (int n = 0; n < names.Count; n += step)
        {
            EbxObject root; SoundWave wave;
            try { root = db.GetPartition(names[n])?.Root; wave = SoundWave.Load(db, names[n]); } catch { continue; }
            if (wave is null) continue;
            waves++;
            var chunks = root.GetArray("Chunks").OfType<EbxObject>().Select(c => c["ChunkId"] is Guid g ? g : Guid.Empty).ToList();
            var segments = root.GetArray("Segments").OfType<EbxObject>().Select(s => Convert.ToInt32(s["SamplesOffset"])).ToList();
            for (int v = 0; v < wave.Variations.Count; v++)
            {
                var variation = wave.Variations[v];
                var data = variation.Chunk < chunks.Count ? db.GetChunkData(chunks[variation.Chunk]) : null;
                for (int i = 0; i < variation.SegmentCount && variation.FirstSegment + i < segments.Count; i++)
                {
                    int at = segments[variation.FirstSegment + i];
                    if (data is null || at + 12 > data.Length || data[at] != 0x48) continue;
                    int codec = data[at + 4] & 0xF, frames = (data[at + 8] & 0x3F) << 24 | data[at + 9] << 16 | data[at + 10] << 8 | data[at + 11];
                    if (!tallies.TryGetValue(codec, out var tally)) tallies[codec] = tally = new Tally { Example = names[n] };
                    tally.Segments++;
                    if (EaAudio.Decode(data, at) is not { } pcm) { tally.Unread++; continue; }
                    tally.Seconds += pcm.Seconds;
                    if (pcm.Frames != frames) tally.WrongLength++;
                    if (pcm.Samples.Any(s => s is short.MinValue or short.MaxValue)) tally.Clipped++;
                    if (pcm.Samples.All(s => Math.Abs((int)s) < 4)) tally.Silent++;
                }
            }
        }
        Console.WriteLine($"{waves} waves");
        foreach (var (codec, t) in tallies)
            Console.WriteLine($"codec {codec}: {t.Segments} segments, {t.Seconds:0}s; {t.Unread} unread, {t.WrongLength} of another length, {t.Clipped} clipped, {t.Silent} silent; e.g. {t.Example}");
    }

    sealed class Tally
    {
        public string Example;
        public int Segments, Unread, WrongLength, Clipped, Silent;
        public double Seconds;
    }
}
