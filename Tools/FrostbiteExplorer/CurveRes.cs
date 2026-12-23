using System;
using System.Linq;
using Frostbite;

static partial class Program
{
    /// <summary>curveres {rid hex} - a res by its resource id: name, type, size and its bytes as floats and hex.</summary>
    static void RunCurveRes(AssetDatabase db, string rid)
    {
        ulong id = Convert.ToUInt64(rid.Replace("0x", ""), 16);
        if (!db.ResByRid.TryGetValue(id, out var res)) { Console.WriteLine("not found"); return; }
        var data = db.GetResData(res);
        Console.WriteLine($"{res.Name} type 0x{res.ResType:X8} meta {(res.ResMeta is null ? "" : Convert.ToHexString(res.ResMeta))} {data.Length} bytes");
        for (int o = 0; o < data.Length; o += 16)
        {
            var row = data.Skip(o).Take(16).ToArray();
            var floats = string.Join(" ", Enumerable.Range(0, row.Length / 4).Select(i => BitConverter.ToSingle(row, i * 4).ToString("G5").PadLeft(11)));
            Console.WriteLine($"{o,6:X}: {Convert.ToHexString(row),-32} {floats}");
        }
    }
}
