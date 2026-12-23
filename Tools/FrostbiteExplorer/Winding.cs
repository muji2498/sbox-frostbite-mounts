using System;
using Frostbite;
using Frostbite.Resources;
static partial class Program
{
    // Signed volume of the mesh as stored (Frostbite space). For a closed mesh: >0 means
    // triangles wind counter-clockwise seen from outside in a right-handed reading of the coords.
    static void RunWinding(AssetDatabase db, string name)
    {
        var res = db.Res[name];
        var ms = db.ReadMeshSet(res);
        var lod = ms.Lods[0];
        var buf = lod.ChunkId != Guid.Empty ? db.GetChunkData(lod.ChunkId) : lod.InlineData;
        foreach (var s in lod.Sections)
        {
            if (string.IsNullOrEmpty(s.MaterialName)) continue;
            var d = db.DecodeSection(buf, lod, s);
            double vol = 0; int agree = 0, total = 0;
            for (int i = 0; i + 2 < d.Indices.Length; i += 3)
            {
                var a = d.Positions[d.Indices[i]]; var b = d.Positions[d.Indices[i + 1]]; var c = d.Positions[d.Indices[i + 2]];
                vol += Vector3.Dot(a, Vector3.Cross(b, c)) / 6.0;
                if (d.Normals != null)
                {
                    var fn = Vector3.Cross(b - a, c - a);
                    var vn = d.Normals[d.Indices[i]] + d.Normals[d.Indices[i + 1]] + d.Normals[d.Indices[i + 2]];
                    if (fn.LengthSquared > 0) { total++; if (Vector3.Dot(fn, vn) > 0) agree++; }
                }
            }
            Console.WriteLine($"[{s.MaterialName}] signed volume {vol:F5}  cross(b-a,c-a) agrees with vertex normal: {agree}/{total}");
        }
    }
}
