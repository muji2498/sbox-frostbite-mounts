using System;
using System.Linq;
using Frostbite;

static partial class Program
{
    /// <summary>xascheck {wave...} - decode each wave's first variation; curvature at frame joins vs inside frames, per channel; and write a wav.</summary>
    static void RunXasCheck(AssetDatabase db, string[] waves)
    {
        foreach (var name in waves)
        {
            var wave = Frostbite.Audio.SoundWave.Load(db, name);
            var parts = Enumerable.Range(0, wave?.Variations.Count ?? 0).Select(v => wave.Once(v)).Where(p => p != null).ToList();
            if (parts.Count > 1)
            {
                // joins between consecutive variations vs. inside them (channel 0)
                double inside = 0, join = 0; int ni = 0;
                for (int k = 0; k + 1 < parts.Count; k++)
                {
                    var a = parts[k]; var b = parts[k + 1]; int c = a.Channels;
                    join += Math.Abs(b.Samples[0] - 2.0 * a.Samples[(a.Frames - 1) * c] + a.Samples[(a.Frames - 2) * c]);
                }
                for (int i = 2; i < parts[0].Frames; i++) { inside += Math.Abs(parts[0].Samples[i * parts[0].Channels] - 2.0 * parts[0].Samples[(i - 1) * parts[0].Channels] + parts[0].Samples[(i - 2) * parts[0].Channels]); ni++; }
                Console.WriteLine($"{parts.Count} variations, {parts.Sum(p => p.Seconds):0}s: variation joins {join / (parts.Count - 1):0} vs inside {inside / ni:0}");
            }
            var pcm = wave?.Once(0);
            if (pcm is null) { Console.WriteLine($"{name}: no audio"); continue; }
            int ch = pcm.Channels, frames = pcm.Frames;
            var line = $"{name.Split('/').Last()}: {ch} ch {pcm.Seconds:0.0}s";
            for (int c = 0; c < ch; c++)
            {
                double inside = 0, joins = 0; int ni = 0, nj = 0; double peak = 0;
                for (int i = 2; i < frames; i++)
                {
                    double e = Math.Abs(pcm.Samples[i * ch + c] - 2.0 * pcm.Samples[(i - 1) * ch + c] + pcm.Samples[(i - 2) * ch + c]);
                    peak = Math.Max(peak, Math.Abs((double)pcm.Samples[i * ch + c]));
                    if (i % 128 == 0) { joins += e; nj++; } else if (i % 32 > 2) { inside += e; ni++; }
                }
                line += $" | ch{c} in {inside / ni:0} join {joins / Math.Max(1, nj):0} peak {peak:0}";
            }
            Console.WriteLine(line);
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), name.Split('/').Last() + ".wav");
            using var w = new System.IO.BinaryWriter(System.IO.File.Create(path));
            int bytes = pcm.Samples.Length * 2;
            w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)ch); w.Write(pcm.SampleRate); w.Write(pcm.SampleRate * ch * 2); w.Write((short)(ch * 2)); w.Write((short)16); w.Write("data"u8); w.Write(bytes);
            foreach (var s in pcm.Samples) w.Write(s);
        }
    }
}
