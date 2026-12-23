using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    static void RunResTypes(AssetDatabase db)
    {
        foreach (var g in db.Res.Values.GroupBy(r => r.ResType).OrderByDescending(g => g.Count()).Take(40))
            Console.WriteLine($"{g.Key:X8}: {g.Count(),6}  e.g. {g.First().Name}");
    }
}
