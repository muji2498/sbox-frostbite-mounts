using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Frostbite;
using Frostbite.Ebx;
using Frostbite.Resources;
static partial class Program
{
    static void RunSkelMatch(AssetDatabase db)
    {
        var rx = new Regex(@"(_ske\d*|_skel|skeleton|skeletonasset)$|masterskel|^characters/rigs/");
        var skels = new List<Skeleton>();
        foreach (var e in db.Ebx.Values.Where(e => rx.IsMatch(e.Name)))
        {
            try { var s = Skeleton.FromEbx(e.Name, new EbxReader(db.GetEbxData(e)).ReadPartition().Root); if (s != null) skels.Add(s); } catch { }
        }
        Console.WriteLine($"{skels.Count} skeletons");
        foreach (var g in skels.GroupBy(s => s.BoneCount).Where(g => g.Count() > 1).OrderByDescending(g => g.Count()).Take(8))
            Console.WriteLine($"  {g.Key} bones: {string.Join(", ", g.Select(s => s.Name).Take(6))}");

        int skinned = 0, exact = 0, none = 0, ambiguous = 0;
        var noneCounts = new Dictionary<int, int>();
        foreach (var r in db.Res.Values.Where(r => r.ResType == MeshSet.ResType))
        {
            MeshSet ms; try { ms = db.ReadMeshSet(r); } catch { continue; }
            if (ms.Type != MeshType.Skinned) continue;
            skinned++;
            var c = skels.Where(s => s.BoneCount == ms.BoneCount).ToList();
            if (c.Count == 0) { none++; noneCounts[ms.BoneCount] = noneCounts.GetValueOrDefault(ms.BoneCount) + 1; }
            else if (c.Count == 1) exact++;
            else ambiguous++;
        }
        Console.WriteLine($"skinned {skinned}: unique match {exact}, ambiguous {ambiguous}, none {none}");
        Console.WriteLine("no-match bone counts: " + string.Join(" ", noneCounts.OrderByDescending(k => k.Value).Take(15).Select(k => $"{k.Key}:{k.Value}")));
    }
}
