using System;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
using Frostbite.Ebx;
using Frostbite.Resources;
static partial class Program
{
    static void RunRigInfo(AssetDatabase db)
    {
        var lib = AntLibrary.Load(db, Console.WriteLine);
        var bank = AntLibrary.LoadBank(db, "animations/antanimations/gameplay/weapons/ak12/ak12_antstate_chunk");
        var anim = bank.Objects.First(o => o.Name == "ReloadClipEmpty Anim");
        var ch = lib.Channels(anim);
        Console.WriteLine("channels: " + string.Join(" ", ch.Select(c => c.Name + (c.Kind == AntChannelKind.Position ? ".t" : c.Kind == AntChannelKind.Rotation ? "" : "?"))));
        var antSk = lib.Skeletons.First(s => s.Name == "Warsaw1pAntSke01");
        var joints = antSk["Joints"] as object[];
        Console.WriteLine("JointInfo fields: " + string.Join(",", ((AntObject)joints[0]).Fields.Keys));
        Console.WriteLine("joint0: " + Fmt2(joints[0]));
        Console.WriteLine("joint5: " + Fmt2(joints[5]));
        foreach (var name in new[] { "animations/skeletons/warsaw1pmasterskeleton", "animations/skeletons/warsaw1pantske01" })
        {
            try
            {
                var s = Skeleton.FromEbx(name, new EbxReader(db.GetEbxData(name)).ReadPartition().Root);
                Console.WriteLine($"{name}: {s?.BoneCount} bones; Wep: {string.Join(" ", s.BoneNames.Where(b => b.StartsWith("Wep")).Take(12))}");
                Console.WriteLine("   first: " + string.Join(" ", s.BoneNames.Take(30)));
            }
            catch (Exception e) { Console.WriteLine($"{name}: {e.Message}"); }
        }
        foreach (var mesh in new[] { "characters/arms1p/us_1parms01/us_1parms01_mesh", "gameplay/weapons/ak12/ak12_mesh1p_mesh", "gameplay/weapons/ak12/ak12_mesh3p_mesh", "gameplay/weapons/ak12/ak12_regmag_mesh", "gameplay/weapons/ak12/ak12_barrel_mesh" })
        {
            var ms = db.ReadMeshSet(db.Res[mesh]);
            var lod = ms.Lods[0]; var buf = db.GetLodBuffer(lod);
            int max = -1; var sections = 0;
            foreach (var s in lod.Sections.Where(s => !string.IsNullOrEmpty(s.MaterialName))) { sections++; var d = db.DecodeSection(buf, lod, s); if (d.BoneIndices == null) continue; for (int k = 0; k < d.BoneIndices.Length; k++) if (d.BoneWeights[k] > 0 && (d.BoneIndices[k] & 0x8000) == 0) max = Math.Max(max, d.BoneIndices[k]); }
            Console.WriteLine($"{mesh}: type {ms.Type} bones {ms.BoneCount} maxUsed {max} sections {sections}");
        }
    }
}
