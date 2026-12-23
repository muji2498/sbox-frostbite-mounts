using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>chunkhex {guid} {from} {len} - raw chunk bytes.</summary>
    static void RunChunkHex(AssetDatabase db, string guid, int from, int len)
    {
        var d = db.GetChunkData(Guid.Parse(guid));
        Console.WriteLine($"len {d.Length}");
        for (int o = from; o < Math.Min(d.Length, from + len); o += 32) Console.WriteLine($"{o:X6}: " + BitConverter.ToString(d, o, Math.Min(32, d.Length - o)).Replace("-", " "));
    }
}
