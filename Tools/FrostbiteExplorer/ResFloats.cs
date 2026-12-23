using System;
using Frostbite;
static partial class Program
{
    /// <summary>resfloats {res name} {hex start} {hex length} - a res's bytes as rows of four floats beside their hex words.</summary>
    static void RunResFloats(AssetDatabase db, string name, int start, int length)
    {
        var data = db.GetResData(db.Res[name]);
        Console.WriteLine($"size {data.Length:X}");
        for (int o = start; o < Math.Min(data.Length, start + length); o += 16)
        {
            var words = new string[4]; var floats = new string[4];
            for (int k = 0; k < 4 && o + k * 4 + 4 <= data.Length; k++)
            {
                words[k] = BitConverter.ToUInt32(data, o + k * 4).ToString("X8");
                floats[k] = BitConverter.ToSingle(data, o + k * 4).ToString("0.###").PadLeft(10);
            }
            Console.WriteLine($"{o:X6}: {string.Join(" ", words)}  {string.Join(" ", floats)}");
        }
    }
}
