using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>havoknp {res name} - runs of 128 byte compound instances (rotation rows, translation, scale, part index).</summary>
    static void RunHavokNp(AssetDatabase db, string name)
    {
        var data = db.GetResData(db.Res[name]);
        float F(int o) => BitConverter.ToSingle(data, o);
        bool Unit(int o) { float x = F(o), y = F(o + 4), z = F(o + 8); return Math.Abs(x * x + y * y + z * z - 1) < 2e-3; }
        bool Record(int o) => o + 0x80 <= data.Length && Unit(o) && Unit(o + 16) && Unit(o + 32) && float.IsFinite(F(o + 48)) && F(o + 64) > 0;
        for (int o = 0; o + 0x100 <= data.Length; o += 16)
        {
            if (!Record(o) || !Record(o + 0x80)) continue;
            int n = 0, ordered = 0; var scales = new System.Collections.Generic.Dictionary<string, int>();
            int p = o;
            for (; Record(p); p += 0x80, n++)
            {
                if ((BitConverter.ToUInt32(data, p + 0x54) & 0xFFFF) == n) ordered++;
                var s = $"{F(p + 64):0.##},{F(p + 68):0.##},{F(p + 72):0.##}";
                scales[s] = (scales.TryGetValue(s, out var c) ? c : 0) + 1;
            }
            Console.WriteLine($"run @{o:X6} count {n} index==position {ordered} end @{p:X6}");
            Console.WriteLine("  +54 words: " + string.Join(" ", Enumerable.Range(0, Math.Min(n, 12)).Select(i => BitConverter.ToUInt32(data, o + i * 0x80 + 0x54).ToString("X8"))));
            Console.WriteLine("  scales: " + string.Join("  ", scales.OrderByDescending(k => k.Value).Take(8).Select(k => $"{k.Key} x{k.Value}")));
            o = p;
        }
    }
}
