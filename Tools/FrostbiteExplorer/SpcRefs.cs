using System;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    /// <summary>spcrefs {spc names...} - what a sound patch configuration plays: its referenced data and patch.</summary>
    static void RunSpcRefs(AssetDatabase db, string[] names)
    {
        foreach (var name in names)
        {
            var root = db.GetPartition(name)?.Root;
            if (root == null) { Console.WriteLine($"{name}: none"); continue; }
            Console.WriteLine($"== {name} ({root.Type})");
            string N(object p) => p is EbxPointer { External: { } e } ? (db.ResolveFileGuid(e.FileGuid, "sound/") ?? e.FileGuid.ToString()) : "-";
            Console.WriteLine($"   Sound -> {N(root["Sound"])}");
            foreach (var r in root.GetArray("ReferencedData").OfType<EbxObject>())
            {
                var dataName = N(r["SoundData"]);
                var dataRoot = dataName.StartsWith("sound/") ? db.GetPartition(dataName)?.Root : null;
                string extra = "";
                if (dataRoot?.Type == "SoundWaveAsset")
                    extra = $" wave ch{dataRoot["ChannelCount"]} vars {dataRoot.GetArray("RuntimeVariations").Count} segs {dataRoot.GetArray("Segments").Count} len {string.Join("/", dataRoot.GetArray("Segments").OfType<EbxObject>().Take(6).Select(s => $"{Convert.ToSingle(s["SegmentLength"]):0.00}"))}";
                Console.WriteLine($"   {dataRoot?.Type ?? "?",-22} {dataName}{extra}  (owner {N(r["DataOwner"])})");
            }
        }
    }
}
