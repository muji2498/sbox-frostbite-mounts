using System;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    static void RunSpcParams(AssetDatabase db, string[] names)
    {
        if (names.Length == 1 && names[0].StartsWith("re:")) names = db.Ebx.Keys.Where(k => System.Text.RegularExpressions.Regex.IsMatch(k, names[0][3..])).OrderBy(k => k).ToArray();
        foreach (var name in names)
        {
            var root = db.GetPartition(name)?.Root;
            if (root == null) { Console.WriteLine($"{name}: none"); continue; }
            var ps = root.GetArray("ParameterConfigs").Select(p => p as EbxObject ?? (p as EbxPointer)?.Internal).Where(p => p != null).Select(p => $"{Convert.ToUInt32(p["NameHash"]):x8}={Convert.ToSingle(p["Value"]):0.###}");
            Console.WriteLine($"{name.Split('/').Last(),-40} {string.Join(" ", ps)}");
        }
    }
    static void RunWaveLayout(AssetDatabase db, string name)
    {
        var root = db.GetPartition(name).Root;
        var segs = root.GetArray("Segments").OfType<EbxObject>().ToList();
        int i = 0;
        foreach (var v in root.GetArray("RuntimeVariations").OfType<EbxObject>())
        {
            int first = Convert.ToInt32(v["FirstSegmentIndex"]), count = Convert.ToInt32(v["SegmentCount"]);
            Console.WriteLine($"var {i++,2}: chunk {v["ChunkIndex"]} segs {first}+{count} loop {v["FirstLoopSegmentIndex"]}..{v["LastLoopSegmentIndex"]} lens {string.Join(" ", segs.Skip(first).Take(count).Select(s => $"{Convert.ToSingle(s["SegmentLength"]):0.000}"))}");
        }
    }
}
