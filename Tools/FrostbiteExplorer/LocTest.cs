using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>loctest {id}... - look up string ids in fs_us_loc.</summary>
    static void RunLocTest(AssetDatabase db, string[] ids)
    {
        var bin = db.GetChunkData(Guid.Parse("12379f2d-2040-7711-65f4-c8cc22a33c4d"));
        var hist = db.GetChunkData(Guid.Parse("63d434bd-26d8-73ad-198f-8a057e84f409"));
        int count = BitConverter.ToInt32(bin, 8), entries = BitConverter.ToInt32(bin, 12) + 8, data = BitConverter.ToInt32(bin, 16) + 8;
        string Read(int off) { var sb = new System.Text.StringBuilder(); for (int o = data + off; bin[o] != 0; o++) { int b = bin[o]; int m = BitConverter.ToUInt16(hist, 12 + b * 2); sb.Append((char)(b >= 0x80 && m != 0 ? m : b)); } return sb.ToString(); }
        for (int k = 0; k < 5; k++) Console.WriteLine($"{BitConverter.ToUInt32(bin, entries + k * 8):X8} -> {Read(BitConverter.ToInt32(bin, entries + k * 8 + 4))}");
        for (int k = 0; k < count; k++) { var t = Read(BitConverter.ToInt32(bin, entries + k * 8 + 4)); if (t.Equals("SIEGE OF SHANGHAI", StringComparison.OrdinalIgnoreCase) || t.Equals("DAWNBREAKER", StringComparison.OrdinalIgnoreCase)) Console.WriteLine($"hash {BitConverter.ToUInt32(bin, entries + k * 8):X8} = {t}"); }
        foreach (var id in ids)
        {
            var funcs = new (string, Func<string, uint>)[] {
                ("djb2xor", s => { uint h = 5381; foreach (var c in s) h = (h * 33) ^ c; return h; }),
                ("djb2add", s => { uint h = 5381; foreach (var c in s) h = h * 33 + c; return h; }),
                ("fnv1", s => { uint h = 2166136261; foreach (var c in s) h = (h * 16777619) ^ c; return h; }),
                ("fnv1a", s => { uint h = 2166136261; foreach (var c in s) h = (h ^ c) * 16777619; return h; }),
            };
            foreach (var (fn, f) in funcs)
            foreach (var (label, s) in new[] { ("as is", id), ("lower", id.ToLowerInvariant()) })
            {
                uint h = f(s); var lab = fn + " " + label;
                for (int k = 0; k < count; k++) if (BitConverter.ToUInt32(bin, entries + k * 8) == h) Console.WriteLine($"{id} ({lab} {h:X8}): {Read(BitConverter.ToInt32(bin, entries + k * 8 + 4))}");
            }
        }
    }
}
