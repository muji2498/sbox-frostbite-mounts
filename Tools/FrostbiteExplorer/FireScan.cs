using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    /// <summary>Where do the guns' fire animations live? Resolve every fire clip controller in the level set to the bank holding its clip.</summary>
    static void RunFireScan(AssetDatabase db, string id)
    {
        var lib = AntLibrary.Load(db, null);
        var reverse = new Dictionary<Guid, Guid>();
        foreach (var kv in lib.Set.GuidMap) reverse.TryAdd(kv.Value, kv.Key);

        // every ANT bank we can find: weapon banks by name
        var owner = new Dictionary<Guid, string>();
        var bankNames = db.Ebx.Keys.Where(k => k.StartsWith("animations/antanimations/", StringComparison.OrdinalIgnoreCase)).ToList();
        Console.WriteLine($"{bankNames.Count} anim ebx");
        foreach (var name in bankNames)
        {
            AntBank bank = null;
            try { bank = AntLibrary.LoadBank(db, name); } catch { }
            if (bank == null) continue;
            foreach (var o in bank.Objects.Where(o => o.Type.EndsWith("AnimationAsset")))
                owner.TryAdd(o.Guid, $"{name.Replace("animations/antanimations/", "")} :: {o.Name} ({o.Type.Replace("AnimationAsset", "")}{(o.Get("Additive", false) ? " add" : "")})");
        }
        Console.WriteLine($"{owner.Count} animations indexed");

        foreach (var c in lib.Set.Objects.Where(o => o.Type == "ClipControllerData" && o.Name != null && System.Text.RegularExpressions.Regex.IsMatch(o.Name, "(?i)fire")))
        {
            var anim = c["Anim"] is Guid g ? g : Guid.Empty;
            var full = reverse.TryGetValue(anim, out var f) ? f : anim;
            var inSet = lib.Set.ByGuid.GetValueOrDefault(anim) ?? lib.Set.ByGuid.GetValueOrDefault(full); var where = owner.GetValueOrDefault(full) ?? owner.GetValueOrDefault(anim) ?? (inSet != null ? $"LEVEL SET {inSet.Type} {inSet.Name}" : $"? {full}");
            if (id != "all" && !where.Contains(id, StringComparison.OrdinalIgnoreCase) && !where.StartsWith("?") && !where.StartsWith("LEVEL")) continue;
            Console.WriteLine($"  {c.Name,-28} -> {where}");
        }
    }
}
