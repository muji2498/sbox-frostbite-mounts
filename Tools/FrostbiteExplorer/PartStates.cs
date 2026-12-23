using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
using Frostbite.Resources;
static partial class Program
{
    /// <summary>
    /// partstates {blueprint} {mesh} - a destructible object's parts: each PartComponentData's health states (the
    /// health each starts at, the mesh part it shows, what it spawns), then which mesh parts each section's
    /// triangles belong to (a composite mesh's vertices carry their part in their first bone index).
    /// </summary>
    static void RunPartStates(AssetDatabase db, string blueprint, string mesh)
    {
        var part = db.GetPartition(blueprint);
        int c = 0;
        foreach (var o in part.Objects.Where(o => o.Type == "PartComponentData"))
        {
            var states = o.GetArray("HealthStates") ?? new List<object>();
            var text = states.Select(s => EbxObject.From(s)).Where(s => s != null).Select(s =>
            {
                var idx = Convert.ToUInt32(s["PartIndex"]);
                var objs = (s.GetArray("Objects") ?? new List<object>()).Select(x => EbxObject.From(x)?["Blueprint"] is EbxPointer { External: { } e } ? (db.ResolveFileGuid(e.FileGuid, "") ?? "?").Split('/').Last() : "-");
                return $"h{s["Health"]}:part {(idx == uint.MaxValue ? "none" : idx.ToString())}{(s["CanSupportOtherParts"] is true ? " sup" : "")}{(objs.Any() ? " +" + string.Join(",", objs) : "")}";
            });
            var links = (o.GetArray("PartLinks") ?? new List<object>()).Select(l => EbxObject.From(l)).Where(l => l != null).Select(l => $"{l["PartComponentIndex1"]}-{l["PartComponentIndex2"]}");
            Console.WriteLine($"component {c++} fragile={o["IsFragile"]} supported={o["IsSupported"]} links=[{string.Join(" ", links)}]: {string.Join("  |  ", text)}");
        }
        foreach (var o in part.Objects.Where(o => o.Type is "StaticModelHealthComponentData" or "StaticModelPhysicsComponentData"))
            Console.WriteLine($"{o.Type}: " + string.Join(" ", o.Fields.Where(f => f.Value is not (List<object> or EbxObject)).Select(f => $"{f.Key}={f.Value}")));

        var ms = db.ReadMeshSet(db.Res[mesh]);
        Console.WriteLine($"mesh {ms.Type}, {ms.PartTransforms.Length} shared part transforms");
        var lod = ms.Lods[0];
        Console.WriteLine($"lod0 {lod.PartTransforms.Length} part transforms");
        var saved = (lod.PartTransforms, ms.PartTransforms);
        lod.PartTransforms = Array.Empty<BoneTransform>();
        var buffer = db.GetLodBuffer(lod);
        for (int i = 0; i < lod.Sections.Count; i++)
        {
            var s = lod.Sections[i];
            var d = MeshDecoder.Decode(buffer, lod, s, false);
            var counts = new SortedDictionary<int, int>();
            if (d.BoneIndices != null)
                for (int t = 0; t + 2 < d.Indices.Length; t += 3)
                {
                    int p = d.BoneIndices[d.Indices[t] * 4];
                    counts[p] = counts.GetValueOrDefault(p) + 1;
                }
            Console.WriteLine($"section {i} [{s.MaterialName}] tris by part: {(d.BoneIndices == null ? "no parts" : string.Join(" ", counts.Select(kv => $"{kv.Key}:{kv.Value}")))}");
        }
        lod.PartTransforms = saved.Item1;
    }
}
