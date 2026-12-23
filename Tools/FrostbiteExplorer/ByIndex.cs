using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    static void RunByIndex(AssetDatabase db, string enumName)
    {
        var lib = AntLibrary.Load(db, null);
        var e = lib.Named(enumName);
        foreach (var o in lib.Set.Objects.Where(o => o.Type == "IndexChooserData" && o["IndexAsset"] is Guid g && g == e.Guid))
        {
            var subs = (o["ChoiceSubjects"] as object[] ?? Array.Empty<object>()).Select((x, i) => $"{i}:{(x is Guid gg && lib.Set.ByGuid.TryGetValue(gg, out var so) ? so.Name : "-")}");
            Console.WriteLine($"{o.Name}: {string.Join(" | ", subs)}");
        }
    }
}