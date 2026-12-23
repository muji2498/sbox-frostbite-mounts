using System;
using System.Linq;
using Frostbite;
using Frostbite.Fb2013;

static partial class Program
{
    /// <summary>sdbprobe {shaderdb res} {graph} - a graph's solutions' raw bytes, and where the database's DXBC blobs are.</summary>
    static void RunSdbProbe(AssetDatabase db, string res, string graph)
    {
        var data = db.GetResData(db.Res[res]);
        var dxbc = new System.Collections.Generic.List<int>();
        for (int at = 0; (at = data.AsSpan(at).IndexOf("DXBC"u8) is var h && h >= 0 ? at + h : -1) >= 0; at++) dxbc.Add(at);
        Console.WriteLine($"{data.Length} bytes, {dxbc.Count} DXBC blobs, first at {string.Join(",", dxbc.Take(5).Select(x => x.ToString("X")))} last {dxbc.LastOrDefault():X}");
        foreach (var (d, s) in ShaderDatabase.SolutionsOf(data, ShaderDatabase.Hash(graph)).Take(12))
            Console.WriteLine($"db {d} solution @{s:X}: {BitConverter.ToString(data, s, 80).Replace("-", " ")}");
        // what precedes the first blob
        if (dxbc.Count > 0) Console.WriteLine($"before first blob: {BitConverter.ToString(data, dxbc[0] - 64, 64).Replace("-", " ")}");
        if (dxbc.Count > 1) Console.WriteLine($"before second blob: {BitConverter.ToString(data, dxbc[1] - 64, 64).Replace("-", " ")}");
    }
}
