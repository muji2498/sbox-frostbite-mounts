using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    /// <summary>weaponclips {ids...} - the WeaponAsset whose controllers play each gun's bank, and its fire controllers.</summary>
    static void RunWeaponClips(AssetDatabase db, string[] ids)
    {
        var lib = AntLibrary.Load(db, null);
        var weapons = lib.Set.Objects.Where(o => o.Type == "WeaponAsset").ToList();
        foreach (var id in ids)
        {
            var bank = AntLibrary.LoadBank(db, $"animations/antanimations/gameplay/weapons/{id}/{id}_antstate_chunk");
            if (bank == null) { Console.WriteLine($"{id}: no bank"); continue; }
            var mine = new HashSet<Guid>(bank.Objects.Select(o => lib.Set.GuidMap.TryGetValue(o.Guid, out var s) ? s : o.Guid));
            var ranked = weapons.Select(w => (w, n: Ctrls(lib, w).Count(c => c["Anim"] is Guid a && mine.Contains(a)))).Where(x => x.n > 0).OrderByDescending(x => x.n).ToList();
            Console.WriteLine($"== {id}: {string.Join(", ", ranked.Take(4).Select(x => $"{x.w.Name}({x.n}/{Ctrls(lib, x.w).Count()})"))}");
            if (ranked.Count == 0) continue;
            foreach (var c in Ctrls(lib, ranked[0].w).Where(c => System.Text.RegularExpressions.Regex.IsMatch(c.Name ?? "", "(?i)fire|bolt|slide|shot|cycle")).OrderBy(c => c.Name))
            {
                var a = c["Anim"] is Guid g ? g : Guid.Empty;
                var src = mine.Contains(a) ? "own" : lib.SharedAnimation(c.Name) != null ? "shared" : "?";
                Console.WriteLine($"   {c.Name,-30} {src,-6} fpsScale {c.Get("FPSScale", 1f)} ticks {c.Get("NumTicks", 0)} modes {c.Get("Modes", 0)} type {c.Get("Type", 0)}");
            }
        }
    }

    static IEnumerable<AntObject> Ctrls(AntLibrary lib, AntObject weapon) =>
        (weapon["Weapons"] as object[] ?? Array.Empty<object>()).OfType<Guid>().Select(g => lib.Set.ByGuid.GetValueOrDefault(g)).Where(o => o?.Type == "ClipControllerData");
}
