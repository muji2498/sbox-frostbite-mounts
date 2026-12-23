using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    /// <summary>banktags {gun} - the tag objects of a gun's 1p ANT bank and what references them.</summary>
    static void RunBankTags(AssetDatabase db, string id)
    {
        var bank = AntLibrary.LoadBank(db, $"animations/antanimations/gameplay/weapons/{id}/{id}_antstate_chunk");
        foreach (var g in bank.Objects.GroupBy(o => o.Type).OrderByDescending(g => g.Count())) Console.WriteLine($"{g.Count(),4} {g.Key}");
        foreach (var o in bank.Objects.Where(o => o.Type.Contains("Tag") || o.Type.Contains("Event") || o.Type.Contains("Sound")).Take(60))
            Console.WriteLine($"{o.Type} {o.Name} " + string.Join(" ", o.Fields.Where(kv => !kv.Key.StartsWith("__")).Select(kv => $"{kv.Key}={(kv.Value is object[] a ? $"[{a.Length}]" : kv.Value)}")));
    }
}
