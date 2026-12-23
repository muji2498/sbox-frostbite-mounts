using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    /// <summary>groupcheck {partition} - places a static model group's 128 byte havok instances with their axes as rows and as
    /// columns, and compares each placed mesh's bounds with the group's own part bounds.</summary>
    static void RunGroupCheck(AssetDatabase db, string partitionName)
    {
        var partition = db.GetPartition(partitionName);
        foreach (var group in partition.Objects.Where(o => o.Type == "StaticModelGroupEntityData"))
        {
            var asset = group.GetArray("Components").Select(D).Where(c => c != null).SelectMany(c => c.GetArray("PhysicsBodies").Select(D))
                .Select(b => b?.GetObject("Asset")).FirstOrDefault(a => a?["Name"] is string);
            if (asset == null) continue;
            var data = db.GetResData(db.Res[(string)asset["Name"]]);
            float F(int o) => BitConverter.ToSingle(data, o);
            int start = -1;
            for (int o = 0; o + 256 <= data.Length && start < 0; o += 16)
                if (Unit(o) && Unit(o + 16) && Unit(o + 32) && (BitConverter.ToUInt32(data, o + 84) & 0xFFFF) == 0 && Unit(o + 128)) start = o;
            bool Unit(int o) { float x = F(o), y = F(o + 4), z = F(o + 8); return Math.Abs(x * x + y * y + z * z - 1) < 2e-3; }
            var records = new Dictionary<int, int>();
            for (int o = start, prev = -1; o + 128 <= data.Length && Unit(o) && Unit(o + 16) && (int)(BitConverter.ToUInt32(data, o + 84) & 0xFFFF) > prev; o += 128)
                records[prev = (int)(BitConverter.ToUInt32(data, o + 84) & 0xFFFF)] = o;

            var boxes = group.GetArray("PartBoundingBoxes").Select(D).ToList();
            double errRows = 0, errCols = 0; int n = 0;
            foreach (var member in group.GetArray("MemberDatas").Select(D))
            {
                if (member?["MeshAsset"] is not EbxPointer { External: { } ext } || db.ResolveFileGuid(ext.FileGuid, "") is not { } meshName || !db.Res.ContainsKey(meshName)) continue;
                var ms = db.ReadMeshSet(db.Res[meshName]);
                int first = unchecked((int)Convert.ToInt64(member.GetObject("PhysicsPartRange")?["First"] ?? -1));
                int per = Convert.ToInt32(member["PhysicsPartCountPerInstance"] ?? 0), count = Convert.ToInt32(member["InstanceCount"] ?? 0);
                if (first < 0 || per <= 0) continue;
                for (int i = 0; i < count; i++)
                {
                    int part = first + i * per;
                    if (!records.TryGetValue(part, out int o) || part >= boxes.Count || boxes[part] is not { } box) continue;
                    // Only turned instances tell the two apart.
                    if (Math.Abs(F(o) - 1) < 1e-3 || Math.Abs(F(o + 20) - 1) > 1e-3) continue;
                    var bmin = V3(box.GetObject("min")); var bmax = V3(box.GetObject("max"));
                    errRows += Err(true); errCols += Err(false); n++;
                    if (n <= 4) Console.WriteLine($"  part {part} box {bmin}..{bmax} mesh {ms.BoundsMin}..{ms.BoundsMax} at {F(o+48)},{F(o+52)},{F(o+56)} {meshName.Split('/').Last()}");
                    double Err(bool rows)
                    {
                        var mn = new Vector3(float.MaxValue); var mx = new Vector3(float.MinValue);
                        foreach (var c in Corners(ms.BoundsMin, ms.BoundsMax))
                        {
                            float s = F(o + 64);
                            Vector3 Axis(int k) => new(F(o + k * 16), F(o + k * 16 + 4), F(o + k * 16 + 8));
                            Vector3 p = rows
                                ? Axis(0) * c.x + Axis(1) * c.y + Axis(2) * c.z
                                : new Vector3(Vector3.Dot(Axis(0), c), Vector3.Dot(Axis(1), c), Vector3.Dot(Axis(2), c));
                            p = p * s + new Vector3(F(o + 48), F(o + 52), F(o + 56));
                            mn = Vector3.Min(mn, p); mx = Vector3.Max(mx, p);
                        }
                        return (mn - bmin).Length + (mx - bmax).Length;
                    }
                }
            }
            Console.WriteLine($"{asset["Name"]}: {records.Count} instances, {n} turned; mean bounds error axes as rows {errRows / Math.Max(n, 1):0.###} m, as columns {errCols / Math.Max(n, 1):0.###} m");
        }
        static EbxObject D(object v) => v switch { EbxObject o => o, EbxPointer { Internal: { } i } => i, _ => null };
        static Vector3 V3(EbxObject v) => new(Convert.ToSingle(v["x"]), Convert.ToSingle(v["y"]), Convert.ToSingle(v["z"]));
        static IEnumerable<Vector3> Corners(Vector3 a, Vector3 b)
        {
            for (int k = 0; k < 8; k++) yield return new((k & 1) != 0 ? b.x : a.x, (k & 2) != 0 ? b.y : a.y, (k & 4) != 0 ? b.z : a.z);
        }
    }
}
