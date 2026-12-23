using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    // every animation in a gun's third person bank: name, additive, frames
    static void RunClipNames3p(AssetDatabase db, string[] ids)
    {
        var lib = AntLibrary.Load(db, null);
        foreach (var id in ids)
        {
            var bank = AntLibrary.LoadBank(db, $"animations/antanimations/gameplay/weapons/{id}/{id}_3p_antstate_chunk");
            if (bank == null) { Console.WriteLine($"{id}: no 3p bank"); continue; }
            foreach (var o in bank.Objects.Where(o => o.Type.EndsWith("AnimationAsset")))
            {
                string info;
                try { var c = lib.Decode(o); info = c == null ? "NULL" : $"{c.FrameCount}fr ch{c.Channels.Count}"; } catch (Exception e) { info = "err " + e.Message; }
                Console.WriteLine($"{id}: {o.Name,-40} add {o.Get("Additive", false),-5} {info}");
            }
        }
    }
}
