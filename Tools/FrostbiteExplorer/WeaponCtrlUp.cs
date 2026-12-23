using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    static void RunWeaponCtrlUp(AssetDatabase db, string id, string ctrl, int up)
    {
        var lib = AntLibrary.Load(db, null);
        BuildRefs(lib);
        var bank = AntLibrary.LoadBank(db, $"animations/antanimations/gameplay/weapons/{id}/{id}_antstate_chunk");
        var w = lib.WeaponAssetFor(bank);
        foreach (var g in (w["Weapons"] as object[]).OfType<Guid>())
        {
            var c = lib.Set.ByGuid[g];
            if (!string.Equals(c.Name, ctrl, StringComparison.OrdinalIgnoreCase)) continue;
            Console.WriteLine($"{w.Name}: {c.Type} {c.Name} {Short(c.Guid)}");
            Up(lib, c, "  ^ ", up, new System.Collections.Generic.HashSet<Guid>());
        }
    }
}