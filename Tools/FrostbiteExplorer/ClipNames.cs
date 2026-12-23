using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
static partial class Program
{
    static void RunClipNames(AssetDatabase db, string[] ids)
    {
        var lib = AntLibrary.Load(db, null);
        foreach (var id in ids)
        {
            var path = id.Contains('/') ? $"animations/antanimations/gameplay/{id}/{id.Split('/')[1]}_antstate_chunk" : $"animations/antanimations/gameplay/weapons/{id}/{id}_antstate_chunk";
            var bank = AntLibrary.LoadBank(db, path);
            if (bank == null) { Console.WriteLine($"{id}: no bank"); continue; }
            foreach (var o in bank.Objects.Where(o => o.Type.EndsWith("AnimationAsset")))
            {
                AntClip c = null; string err = "";
                try { c = lib.Decode(o); } catch (Exception e) { err = e.Message; }
                var clip = lib.ClipFor(o);
                Console.WriteLine($"{id}: {o.Type,-20} {o.Name,-28} add {o.Get("Additive", false),-5} ctrl {(clip != null)} -> {(c == null ? "NULL " + err : $"{c.FrameCount}fr ch{c.Channels.Count}")}");
            }
        }
    }
}
