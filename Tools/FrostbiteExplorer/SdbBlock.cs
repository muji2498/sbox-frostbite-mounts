using System;
using System.Linq;
using Frostbite;
using Frostbite.Fb2013;

static partial class Program
{
    /// <summary>sdbblock {shaderdb res} {database} {block} - a parameter block's header and the bytes between its arrays.</summary>
    static void RunSdbBlock(AssetDatabase db, string res, int database, int block)
    {
        var data = db.GetResData(db.Res[res]);
        int o = ShaderDatabase.BlockOffset(data, database, block);
        int size = BitConverter.ToInt32(data, o);
        Console.WriteLine($"block @{o:X} size {size}");
        for (int i = 0; i < 8; i++) Console.WriteLine($"  header +{i * 8}: {BitConverter.ToInt64(data, o + i * 8)}");
        // printable strings in the block, with their offsets
        int run = -1;
        for (int i = o; i <= o + size; i++)
        {
            bool p = i < o + size && data[i] >= 0x20 && data[i] < 0x7f;
            if (p && run < 0) run = i;
            if (!p && run >= 0) { if (i - run >= 4) Console.WriteLine($"  +{run - o:X4}: {System.Text.Encoding.ASCII.GetString(data, run, i - run)}"); run = -1; }
        }
        Console.WriteLine(string.Join("\n", Enumerable.Range(0, (size + 31) / 32).Select(r => $"  {r * 32:X4}: {BitConverter.ToString(data, o + r * 32, Math.Min(32, size - r * 32)).Replace("-", " ")}").Where((_, i) => i < 4 || i > (size / 32) - 30)));
    }
}
