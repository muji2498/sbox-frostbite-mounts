using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    /// <summary>vedump {folder} - every VisualEnvironmentBlueprint under a folder: its components and their plain fields.</summary>
    static void RunVeDump(AssetDatabase db, string folder)
    {
        foreach (var e in db.Ebx.Values.Where(e => e.Name.StartsWith(folder, StringComparison.OrdinalIgnoreCase)).OrderBy(e => e.Name))
        {
            EbxPartition part; try { part = db.GetPartition(e.Name); } catch { continue; }
            if (part?.Root?.Type != "VisualEnvironmentBlueprint") continue;
            Console.WriteLine($"== {e.Name}");
            foreach (var o in part.Objects.Skip(1))
            {
                Console.WriteLine($"  [{o.Type}]");
                foreach (var kv in o.Fields)
                {
                    string v = kv.Value switch
                    {
                        EbxObject vo when vo.Type is "Vec3" or "Vec4" or "Vec2" => string.Join(",", vo.Fields.Values.Select(x => x is float f ? f.ToString("0.###") : x?.ToString())),
                        EbxObject vo => "{" + vo.Type + "}",
                        EbxPointer { External: { } x } => "-> " + (db.ResolveFileGuid(x.FileGuid, "") ?? x.FileGuid.ToString()),
                        EbxPointer p => p.Internal != null ? "-> " + p.Internal.Type : "null",
                        List<object> l => $"list {l.Count}",
                        float f => f.ToString("0.###"),
                        null => "null",
                        _ => kv.Value.ToString(),
                    };
                    Console.WriteLine($"     {kv.Key} = {v}");
                }
            }
        }
    }
}
