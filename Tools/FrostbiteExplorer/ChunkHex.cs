using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    static void RunChunkHex(AssetDatabase db, string guid, int n)
    {
        var data = db.GetChunkData(Guid.Parse(guid));
        Console.WriteLine($"{data?.Length} bytes");
        for (int i = 0; i < Math.Min(n, data.Length); i += 16)
            Console.WriteLine($"{i:x6}: {string.Join(" ", data.Skip(i).Take(16).Select(b => b.ToString("x2")))}  {new string(data.Skip(i).Take(16).Select(b => b >= 32 && b < 127 ? (char)b : '.').ToArray())}");
    }
}
