using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>physmats {filter} [max] - the header words of physics resources whose name contains filter.</summary>
    static void RunPhysMats(AssetDatabase db, string filter, int max)
    {
        foreach (var name in db.Res.Keys.Where(k => k.EndsWith("_physics_win32") && k.Contains(filter, StringComparison.OrdinalIgnoreCase)).OrderBy(k => k).Take(max))
        {
            var data = db.GetResData(db.Res[name]);
            var head = Enumerable.Range(0, 12).Select(i => BitConverter.ToUInt32(data, i * 4).ToString("X")).ToArray();
            uint count = BitConverter.ToUInt32(data, 0x28), at = BitConverter.ToUInt32(data, 0x2C);
            var mats = count < 64 && at + count * 4 <= data.Length ? Enumerable.Range(0, (int)count).Select(i => BitConverter.ToUInt32(data, (int)at + i * 4).ToString("X8")) : new[] { "?" };
            Console.WriteLine($"{name.Split('/').Last(),-48} {data.Length,7} [{string.Join(" ", head)}] mats {string.Join(" ", mats)}");
        }
    }
}
