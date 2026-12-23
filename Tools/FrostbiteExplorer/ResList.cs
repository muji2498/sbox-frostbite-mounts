using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    static void RunResList(AssetDatabase db, string type)
    {
        uint t = Convert.ToUInt32(type, 16);
        foreach (var r in db.Res.Values.Where(r => r.ResType == t).OrderBy(r => r.Name)) { int size = -1; try { size = db.GetResData(r).Length; } catch { } Console.WriteLine($"{r.Name} {size} meta {Convert.ToHexString(r.ResMeta ?? Array.Empty<byte>())}"); }
    }
}
