using System;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
using Frostbite.Resources;
static partial class Program
{
    // Checks vertex bone indices against a skeleton: each vertex's strongest bone should be near it.
    static void RunSkin(AssetDatabase db, string meshName, string skelName)
    {
        var skel = Skeleton.FromEbx(skelName, new EbxReader(db.GetEbxData(skelName)).ReadPartition().Root);
        var res = db.Res[meshName];
        var ms = db.ReadMeshSet(res);
        var lod = ms.Lods[0];
        var buf = lod.ChunkId != Guid.Empty ? db.GetChunkData(lod.ChunkId) : lod.InlineData;
        Console.WriteLine($"skeleton {skel.BoneCount} bones, mesh BoneCount {ms.BoneCount}, mesh BoneIndices {ms.BoneIndices.Length}, lod BoneIndexArray {lod.BoneIndexArray.Length}");

        // hierarchy sanity: child positions should be near parent
        double hd = 0; for (int i = 1; i < skel.BoneCount; i++) if (skel.Parents[i] >= 0) hd += (skel.ModelPose[i].Translation - skel.ModelPose[skel.Parents[i]].Translation).Length;
        Console.WriteLine($"mean parent-child distance {hd / skel.BoneCount:F3}m");

        foreach (var s in lod.Sections.Where(s => !string.IsNullOrEmpty(s.MaterialName)))
        {
            var d = db.DecodeSection(buf, lod, s);
            if (d.BoneIndices == null) { Console.WriteLine($"[{s.MaterialName}] no bones"); continue; }
            double direct = 0, viaMesh = 0, viaList = 0, rnd = 0; int n = 0, proc = 0, maxIdx = 0; var r = new Random(1);
            for (int v = 0; v < d.Positions.Length; v++)
            {
                int b = d.BoneIndices[v * 4];
                if ((b & 0x8000) != 0) { proc++; continue; }
                maxIdx = Math.Max(maxIdx, b);
                var p = d.Positions[v];
                double D(int bi) => bi >= 0 && bi < skel.BoneCount ? (skel.ModelPose[bi].Translation - p).Length : 9;
                direct += D(b);
                viaMesh += b < ms.BoneIndices.Length ? D(ms.BoneIndices[b]) : 9;
                viaList += b < s.BoneList.Length ? D(s.BoneList[b]) : 9;
                rnd += D(r.Next(skel.BoneCount));
                n++;
            }
            Console.WriteLine($"[{s.MaterialName}] verts {n} proc {proc} maxIdx {maxIdx} | mean dist direct {direct / n:F3}  viaMeshBoneIndices {viaMesh / n:F3}  viaSectionBoneList {viaList / n:F3}  random {rnd / n:F3}");
        }
    }
}
