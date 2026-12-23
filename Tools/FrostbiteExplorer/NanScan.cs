using System.Collections.Generic;
using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>nanscan {mesh} - non finite values in a mesh's decoded sections.</summary>
    static void RunNanScan(AssetDatabase db, string name)
    {
        var res = db.Res[name];
        var ms = db.ReadMeshSet(res);
        var lod = ms.Lods[0];
        var buf = db.GetLodBuffer(lod);
        for (int s = 0; s < lod.Sections.Count; s++)
        {
            var sec = lod.Sections[s];
            if (sec.VertexCount == 0 || sec.PrimitiveType != 3) continue;
            var d = db.DecodeSection(buf, lod, sec);
            int bp = d.Positions.Count(p => !float.IsFinite(p.x + p.y + p.z));
            int bn = d.Normals?.Count(p => !float.IsFinite(p.x + p.y + p.z) || p.LengthSquared < 1e-12f) ?? -1;
            int bt = d.Tangents?.Count(p => !float.IsFinite(p.x + p.y + p.z + p.w)) ?? -1;
            int bt0 = d.Tangents?.Count(p => p.x * p.x + p.y * p.y + p.z * p.z < 1e-12f) ?? -1;
            int bu = d.TexCoords0?.Count(p => !float.IsFinite(p.x + p.y) || Math.Abs(p.x) > 1000 || Math.Abs(p.y) > 1000) ?? -1;
            if (d.Tangents != null && d.Normals != null)
            {
                int par = 0; var ws = new System.Collections.Generic.Dictionary<float,int>();
                for (int i = 0; i < d.Tangents.Length; i++) { var t = new Vector3(d.Tangents[i].x, d.Tangents[i].y, d.Tangents[i].z); if (Vector3.Cross(t, d.Normals[i]).LengthSquared < 1e-8f) par++; ws[d.Tangents[i].w] = ws.GetValueOrDefault(d.Tangents[i].w) + 1; }
                Console.WriteLine($"   parallel t/n {par}, w: " + string.Join(" ", ws.Take(6).Select(k => $"{k.Key}:{k.Value}")) + $" uv range {d.TexCoords0?.Min(u=>u.x)}..{d.TexCoords0?.Max(u=>u.x)}");
            }
            Console.WriteLine($"[{s}] {sec.MaterialName} v {sec.VertexCount} badPos {bp} badNormal {bn} badTangent {bt} zeroTangent {bt0} badUV {bu}");
        }
    }
}
