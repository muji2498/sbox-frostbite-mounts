using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>chunkpeek {res} {record offset hex} [from] - one referenced chunk: first bytes from an offset, byte spread, and which row widths make neighbouring rows alike.</summary>
    static void RunChunkPeek(AssetDatabase db, string name, int at, int from)
    {
        var d = db.GetResData(db.Res[name]);
        var c = db.GetChunkData(new Guid(new ReadOnlySpan<byte>(d, at + 4, 16)));
        Console.WriteLine($"chunk {c.Length} bytes");
        for (int i = from; i < Math.Min(c.Length, from + (Environment.GetEnvironmentVariable("PEEK") is string pk ? int.Parse(pk) : 128)); i += 16)
            Console.WriteLine($"{i:X6}  {string.Join(" ", c.Skip(i).Take(16).Select(x => x.ToString("X2")))}");
        var hist = new int[256]; foreach (var b in c) hist[b]++;
        Console.WriteLine("common bytes: " + string.Join(" ", Enumerable.Range(0, 256).OrderByDescending(i => hist[i]).Take(12).Select(i => $"{i:X2}x{hist[i]}")));
        // row width that makes byte rows most alike
        foreach (var w in Enumerable.Range(16, 600).Select(w => (w, err: Enumerable.Range(from, Math.Min(20000, c.Length - from - w)).Average(i => Math.Abs(c[i] - c[i + w])))).OrderBy(x => x.err).Take(6))
            Console.WriteLine($"  width {w.w}: mean diff {w.err:F2}");
    }
}
