using System;
using System.Collections.Generic;
using Frostbite;
static partial class Program
{
    static void TexIdx(AssetDatabase db)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew(); var m = db.TextureByInstanceGuid;
        Console.WriteLine($"{m.Count} in {sw.ElapsedMilliseconds}ms; 03497571 => {m.GetValueOrDefault(Guid.Parse("03497571-de02-62b9-722c-948a40a45f2c"))}");
    }
}
