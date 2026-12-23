using System;
using Frostbite;
static partial class Program
{
    static void RunGuidName(AssetDatabase db, string[] guids)
    {
        foreach (var g in guids) Console.WriteLine($"{g} -> {db.ResolveFileGuid(Guid.Parse(g), "sound/", "gameplay/", "")}");
    }
}
