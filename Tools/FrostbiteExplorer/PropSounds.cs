using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>propsounds - the sound patches stored with props (objects/), and how long finding them by their root type takes.</summary>
    static void RunPropSounds(AssetDatabase db)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var all = db.Ebx.Keys.Where(k => k.StartsWith("objects/", StringComparison.OrdinalIgnoreCase)).ToList();
        var names = all.Where(k => !db.Res.ContainsKey(k)).ToList();
        Console.WriteLine($"{all.Count} objects/ ebx, {names.Count} without a res of their own");
        int found = 0;
        foreach (var n in names)
        {
            string type;
            try { type = new Frostbite.Ebx.EbxReader(db.GetEbxData(n)).RootType; } catch { continue; }
            if (type == "SoundPatchConfigurationAsset") { found++; if (found <= 40) Console.WriteLine(n); }
        }
        Console.WriteLine($"{names.Count} objects/ ebx, {found} sound patches, {sw.Elapsed.TotalSeconds:0.0}s");
    }
}
