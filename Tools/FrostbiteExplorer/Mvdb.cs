using System;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    /// <summary>mvdb {name} - a mesh variation database: each mesh, its materials (by instance) and their texture parameters, named.</summary>
    static void RunMvdb(AssetDatabase db, string name)
    {
        string N(EbxPointer p) => p?.External is { } e ? (db.ResolveFileGuid(e.FileGuid, "") ?? e.FileGuid.ToString()) : "-";
        foreach (var entry in db.GetPartition(name).Root.GetArray("Entries").Select(PDeref).Where(e => e != null))
        {
            Console.WriteLine($"{N(entry["Mesh"] as EbxPointer)} hash {entry["VariationAssetNameHash"]}");
            foreach (var m in entry.GetArray("Materials").Select(PDeref).Where(m => m != null))
            {
                Console.WriteLine($"   material {(m["Material"] as EbxPointer)?.External?.ClassGuid}");
                foreach (var p in m.GetArray("TextureParameters").Select(PDeref).Where(p => p != null))
                    Console.WriteLine($"      {p["ParameterName"],-24} {N(p["Value"] as EbxPointer)}");
            }
        }
    }
}
