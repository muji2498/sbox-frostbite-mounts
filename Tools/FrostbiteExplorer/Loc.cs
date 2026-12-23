using System;
using Frostbite;
static partial class Program
{
    // The localized text of each id given.
    static void RunLoc(AssetDatabase db, string[] ids)
    {
        var text = Localization.Load(db);
        foreach (var id in ids) Console.WriteLine($"{id} = {text?[id] ?? "(none)"}");
    }
}
