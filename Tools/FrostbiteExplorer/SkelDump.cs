using System;
using Frostbite;
using Frostbite.Ebx;
using Frostbite.Resources;
static partial class Program
{
    static void RunSkelDump(AssetDatabase db, string name)
    {
        var s = Skeleton.FromEbx(name, new EbxReader(db.GetEbxData(name)).ReadPartition().Root);
        for (int i = 0; i < s.BoneCount; i++)
        {
            var t = s.ModelPose[i].Translation;
            Console.WriteLine($"{i,3} {s.BoneNames[i],-28} parent {(s.Parents[i] >= 0 ? s.BoneNames[s.Parents[i]] : "-"),-28} pos {t.x,6:F3} {t.y,6:F3} {t.z,6:F3}");
        }
    }
}
