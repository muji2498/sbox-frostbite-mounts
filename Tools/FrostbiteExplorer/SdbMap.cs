using System;
using System.Linq;
using Frostbite;

static partial class Program
{
    /// <summary>The stage of a DXBC blob from its SHDR/SHEX chunk's version token: "ps", "vs", ... or "?".</summary>
    static string StageOf(byte[] data, int at)
    {
        int count = BitConverter.ToInt32(data, at + 28);
        for (int i = 0; i < count && i < 16; i++)
        {
            int off = at + BitConverter.ToInt32(data, at + 32 + i * 4);
            if (off < 0 || off + 12 > data.Length) return "?";
            var tag = System.Text.Encoding.ASCII.GetString(data, off, 4);
            if (tag is "SHDR" or "SHEX")
            {
                int type = BitConverter.ToInt32(data, off + 8) >> 16;
                return type switch { 0 => "ps", 1 => "vs", 2 => "gs", 3 => "hs", 4 => "ds", 5 => "cs", _ => "?" + type };
            }
        }
        return "?";
    }

    /// <summary>sdbmap {shaderdb res} - the database's DXBC blobs in order, in runs by stage, with what's just before each run.</summary>
    static void RunSdbMap(AssetDatabase db, string res)
    {
        var data = db.GetResData(db.Res[res]);
        var blobs = new System.Collections.Generic.List<int>();
        for (int at = 0; ; at++) { int h = data.AsSpan(at).IndexOf("DXBC"u8); if (h < 0) break; at += h; blobs.Add(at); }
        string last = null; int start = 0;
        for (int i = 0; i <= blobs.Count; i++)
        {
            string s = i < blobs.Count ? StageOf(data, blobs[i]) : null;
            if (s == last) continue;
            if (last != null) Console.WriteLine($"  {last} blobs {start}..{i - 1} ({i - start}) @{blobs[start]:X}..{blobs[i - 1]:X}  before: {BitConverter.ToString(data, blobs[start] - 24, 24).Replace("-", " ")}");
            last = s; start = i;
        }
    }
}
