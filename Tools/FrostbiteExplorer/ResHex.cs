using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>reshex {res} [bytes] - a resource's meta and first bytes.</summary>
    static void RunResHex(AssetDatabase db, string name, int bytes)
    {
        var r = db.Res[name];
        var data = db.GetResData(r);
        Console.WriteLine($"{name} type {r.ResType:X8} size {data.Length} meta {Convert.ToHexString(r.ResMeta ?? Array.Empty<byte>())}");
        for (int i = 0; i < Math.Min(bytes, data.Length); i += 16)
            Console.WriteLine($"{i:X4}  {string.Join(" ", data.Skip(i).Take(16).Select(b => b.ToString("X2")))}");
    }
}
