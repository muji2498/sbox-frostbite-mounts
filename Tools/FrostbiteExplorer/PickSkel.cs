using System;
using System.Linq;
using Frostbite;
using Frostbite.Resources;
static partial class Program
{
    static void RunPickSkel(AssetDatabase db, string filter)
    {
        foreach (var r in db.Res.Values.Where(r => r.ResType == MeshSet.ResType && r.Name.Contains(filter)).Take(25))
        {
            var ms = db.ReadMeshSet(r);
            if (ms.Type != MeshType.Skinned) continue;
            var lod = ms.Lods[0];
            var buf = lod.ChunkId != Guid.Empty ? db.GetChunkData(lod.ChunkId) : lod.InlineData;
            int max = -1;
            var decoded = new System.Collections.Generic.List<DecodedSection>();
            foreach (var s in lod.Sections.Where(s => !string.IsNullOrEmpty(s.MaterialName)))
            {
                var d = db.DecodeSection(buf, lod, s);
                decoded.Add(d);
                if (d.BoneIndices == null) continue;
                for (int k = 0; k < d.BoneIndices.Length; k++) if (d.BoneWeights[k] > 0 && (d.BoneIndices[k] & 0x8000) == 0) max = Math.Max(max, d.BoneIndices[k]);
            }
            var sk = db.FindSkeleton(r.Name, ms, new SkeletonFit(lod, decoded));
            Console.WriteLine($"{r.Name.Split('/').Last(),-55} bones {ms.BoneCount,4} maxUsed {max,4} -> {sk?.Name ?? "(none)"} ({sk?.BoneCount})");
        }
    }
}
