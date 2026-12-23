using System;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    /// <summary>fovscan {prefix} [words...] - every distinct type.field with one of the words ("Fov" and "FieldOfView" by default) in its name or its type's, under the prefix, with a sample value and partition.</summary>
    static void RunFovScan(AssetDatabase db, string prefix, string[] words = null)
    {
        if (words is not { Length: > 0 }) words = new[] { "Fov", "FieldOfView" };
        var seen = new System.Collections.Generic.HashSet<string>();
        foreach (var k in db.Ebx.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
        {
            EbxPartition p; try { p = db.GetPartition(k); } catch { continue; }
            foreach (var o in p.Objects)
                foreach (var f in o.Fields)
                    if (words.Any(w => f.Key.Contains(w, StringComparison.OrdinalIgnoreCase) || o.Type.Contains(w, StringComparison.OrdinalIgnoreCase)) && f.Value is not (EbxObject or EbxPointer) && seen.Add(o.Type + "." + f.Key))
                        Console.WriteLine($"{o.Type}.{f.Key} = {f.Value}   ({k})");
        }
    }
}
