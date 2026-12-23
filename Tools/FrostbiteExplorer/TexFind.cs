using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>texfind {substring} - texture res whose names contain it, with their sizes (from the header).</summary>
    static void RunTexFind(AssetDatabase db, string part)
    {
        foreach (var r in db.Res.Values.Where(r => r.ResType == 0x5C4954A6 && r.Name.Contains(part, StringComparison.OrdinalIgnoreCase)).OrderBy(r => r.Name).Take(60))
        {
            var d = db.GetResData(r);
            Console.WriteLine($"{r.Name} {BitConverter.ToUInt16(d, 0x14)}x{BitConverter.ToUInt16(d, 0x16)}");
        }
    }
}
