using System;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
using Frostbite.Resources;
static partial class Program
{
    // do the weapon / arms meshes' bone indices line up with the 1p rig skeleton?
    static void RunRigCheck(AssetDatabase db, string[] meshes)
    {
        Skeleton Load(string n) => Skeleton.FromEbx(n, new EbxReader(db.GetEbxData(n)).ReadPartition().Root);
        var rig = Load("animations/skeletons/warsaw1pantske01");
        var wep = Load("animations/skeletons/weapon/weaponske01");
        Console.WriteLine("weaponske01 vs rig Wep_ bind:");
        for (int i = 0; i < wep.BoneCount; i++)
        {
            int r = Array.IndexOf(rig.BoneNames, wep.BoneNames[i]);
            Console.WriteLine($"  {i,2} {wep.BoneNames[i],-16} {V(wep.ModelPose[i].Translation)} rig#{r} {(r >= 0 ? V(rig.ModelPose[r].Translation) : "")}");
        }
        foreach (var m in meshes)
        {
            var res = db.Res[m];
            var ms = db.ReadMeshSet(res);
            var lod = ms.Lods[0];
            var buf = db.GetLodBuffer(lod);
            foreach (var skel in new[] { rig, wep })
            {
                double sum = 0; int n = 0, bad = 0;
                foreach (var sec in lod.Sections.Where(s => !string.IsNullOrEmpty(s.MaterialName) && s.VertexCount > 0 && s.PrimitiveType == 3))
                {
                    var d = db.DecodeSection(buf, lod, sec);
                    if (d.BoneIndices == null) continue;
                    for (int v = 0; v < d.Positions.Length; v += 7)
                    {
                        int b = d.BoneIndices[v * 4];
                        if ((b & 0x8000) != 0) continue;
                        if (b >= skel.BoneCount) { bad++; continue; }
                        sum += Vector3.DistanceBetween(d.Positions[v], skel.ModelPose[b].Translation); n++;
                    }
                }
                Console.WriteLine($"{m} vs {skel.Name}: avg dist to primary bone {sum / Math.Max(1, n):0.000} m over {n}, out of range {bad}");
            }
        }
    }
}
