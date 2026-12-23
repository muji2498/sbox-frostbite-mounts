using System;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    /// <summary>levelscan {level folder} - per partition: reference objects, static model group members and instances.</summary>
    static void RunLevelScan(AssetDatabase db, string folder)
    {
        int refs = 0, members = 0, instances = 0;
        foreach (var k in db.Ebx.Keys.Where(k => k.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase) || k.Equals(folder + "/" + folder.Split('/').Last(), StringComparison.OrdinalIgnoreCase)).OrderBy(k => k))
        {
            EbxPartition p; try { p = db.GetPartition(k); } catch { continue; }
            if (p?.Root == null || !(p.Root.Type is "WorldPartData" or "SubWorldData" or "LevelData")) continue;
            int r = p.Objects.Count(o => o.Type == "ReferenceObjectData");
            var smg = p.Objects.Where(o => o.Type == "StaticModelGroupEntityData").ToList();
            int m = smg.Sum(s => s.GetArray("MemberDatas").Count);
            int n = smg.Sum(s => s.GetArray("MemberDatas").Select(PDeref).Sum(md => md?.Get("InstanceCount", 0u) is uint u ? (int)u : Convert.ToInt32(md?["InstanceCount"] ?? 0)));
            int withT = smg.Sum(s => s.GetArray("MemberDatas").Select(PDeref).Count(md => md?.GetArray("InstanceTransforms").Count > 0));
            refs += r; members += m; instances += n;
            if (r + m > 0) Console.WriteLine($"{k.Substring(folder.Length + 1),-50} {p.Root.Type,-14} refs {r,4} smg members {m,4} instances {n,5} withTransforms {withT}");
        }
        Console.WriteLine($"total refs {refs} members {members} instances {instances}");
    }
}
static partial class Program
{
    /// <summary>smgparts {partition} - each member's instance count, physics part range and mesh.</summary>
    static void RunSmgParts(AssetDatabase db, string name)
    {
        var p = db.GetPartition(name);
        foreach (var smg in p.Objects.Where(o => o.Type == "StaticModelGroupEntityData"))
        {
            int i = 0, sumParts = 0, maxLast = -1;
            foreach (var md in smg.GetArray("MemberDatas").Select(PDeref))
            {
                var range = md["PhysicsPartRange"] as EbxObject;
                int first = (int)Convert.ToInt64(range?["First"] ?? -1), last = (int)Convert.ToInt64(range?["Last"] ?? -1);
                int n = Convert.ToInt32(md["InstanceCount"]), per = Convert.ToInt32(md["PhysicsPartCountPerInstance"] ?? 0);
                sumParts += n * per; maxLast = Math.Max(maxLast, last);
                if (first < 0 || i++ < 3 || i > smg.GetArray("MemberDatas").Count - 3)
                    Console.WriteLine($"  #{i-1} n {n} per {per} parts {first}..{last} T {md.GetArray("InstanceTransforms").Count} scale {md.GetArray("InstanceScale").Count} var {md.GetArray("InstanceObjectVariation").Count} type {md["MemberType"]}");
            }
            Console.WriteLine($"sum n*per {sumParts} max last {maxLast}");
            Console.WriteLine("fields: " + string.Join(", ", smg.GetArray("MemberDatas").Select(PDeref).First().Fields.Select(f => f.Key)));
        }
    }
}
static partial class Program
{
    /// <summary>smgmatch {partition} {havok res} - lines up physics members with the top level compound instances.</summary>
    static void RunSmgMatch(AssetDatabase db, string name, string resName)
    {
        var p = db.GetPartition(name);
        var data = db.GetResData(db.Res[resName]);
        float F(int o) => BitConverter.ToSingle(data, o);
        var mds = p.Objects.Where(o => o.Type == "StaticModelGroupEntityData").SelectMany(s => s.GetArray("MemberDatas").Select(PDeref)).ToList();
        int withPhys = 0, nonePhys = 0; foreach (var md in mds) { int per = Convert.ToInt32(md["PhysicsPartCountPerInstance"] ?? 0); int n = Convert.ToInt32(md["InstanceCount"]); if (per > 0) withPhys += n; else nonePhys += n; }
        Console.WriteLine($"instances with physics {withPhys}, without {nonePhys}");
        // print first instances of top level, along with the record's trailing 16 bytes
        for (int i = 0; i < 40; i++) { int o = 0x5220 + i * 64; Console.WriteLine($"  [{i}] pos {F(o):F1} {F(o+4):F1} {F(o+8):F1} rot {F(o+16):F2} {F(o+20):F2} {F(o+24):F2} {F(o+28):F2} scale {F(o+32):F2} tail " + string.Join(" ", Enumerable.Range(12, 4).Select(k => BitConverter.ToUInt32(data, o + k * 4).ToString("X8")))); }
        Console.WriteLine("before run: " + string.Join(" ", Enumerable.Range(0, 32).Select(k => BitConverter.ToUInt32(data, 0x5220 - 128 + k * 4).ToString("X8"))));
    }
}
