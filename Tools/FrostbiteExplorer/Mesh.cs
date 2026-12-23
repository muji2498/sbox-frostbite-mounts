using System;
using System.IO;
using System.Linq;
using System.Text;
using Frostbite;
using Frostbite.Resources;
static partial class Program
{
    static byte[] LodBuffer(AssetDatabase db, MeshSetLod lod) => lod.ChunkId != Guid.Empty ? db.GetChunkData(lod.ChunkId) : lod.InlineData;

    static string CheckMesh(AssetDatabase db, ResAssetInfo res, bool verbose, string objPath = null)
    {
        var ms = db.ReadMeshSet(res);
        var lod = ms.Lods[0];
        var buf = LodBuffer(db, lod);
        if (buf == null) return "no buffer";
        if (verbose) Console.WriteLine($"{ms.FullName} type {ms.Type} lods {ms.Lods.Count} bones {ms.BoneCount} bounds {ms.BoundsMin} {ms.BoundsMax} vb {lod.VertexBufferSize} ib {lod.IndexBufferSize} fmt {lod.IndexBufferFormat} idxsize {MeshDecoder.GetIndexSize(lod)} buf {buf.Length}");
        var obj = objPath != null ? new StringBuilder() : null; int vbase = 1;
        foreach (var s in lod.Sections)
        {
            if (s.PrimitiveCount == 0) continue;
            var d = db.DecodeSection(buf, lod, s);
            int bad = d.Indices.Count(i => i < 0 || i >= d.Positions.Length);
            float nerr = d.Normals == null ? -1 : d.Normals.Max(n => MathF.Abs(n.Length - 1));
            int outside = d.Positions.Count(p => p.x < ms.BoundsMin.x - 0.01f || p.y < ms.BoundsMin.y - 0.01f || p.z < ms.BoundsMin.z - 0.01f || p.x > ms.BoundsMax.x + 0.01f || p.y > ms.BoundsMax.y + 0.01f || p.z > ms.BoundsMax.z + 0.01f);
            if (verbose) Console.WriteLine($"  [{s.MaterialName}] v {s.VertexCount} tris {s.PrimitiveCount} strides {string.Join(",", s.StreamStrides.Where(x => x > 0))} elems {string.Join(" ", s.Elements.Select(e => $"{e.Usage:X2}/{e.Format:X2}@{e.StreamIndex}:{e.Offset}"))} badIdx {bad} normErr {nerr:F3} outside {outside} uv0 {R(d.TexCoords0)} uv1 {R(d.TexCoords1)} bones {(d.BoneIndices != null ? d.BoneIndices.Max() : -1)}");
            if (bad > 0 || outside > d.Positions.Length / 10) return $"BAD section {s.MaterialName}: badIdx {bad} outside {outside}";
            if (obj != null)
            {
                foreach (var p in d.Positions) obj.AppendLine($"v {p.x} {p.y} {p.z}");
                if (d.TexCoords0 != null) foreach (var t in d.TexCoords0) obj.AppendLine($"vt {t.x} {1 - t.y}");
                if (d.Normals != null) foreach (var n in d.Normals) obj.AppendLine($"vn {n.x} {n.y} {n.z}");
                obj.AppendLine($"g {s.MaterialName}");
                for (int i = 0; i < d.Indices.Length; i += 3) { int a = d.Indices[i] + vbase, b = d.Indices[i + 1] + vbase, c = d.Indices[i + 2] + vbase; obj.AppendLine($"f {a}/{a}/{a} {b}/{b}/{b} {c}/{c}/{c}"); }
                vbase += d.Positions.Length;
            }
        }
        if (obj != null) File.WriteAllText(objPath, obj.ToString());
        return null;
    }

    static string R(Vector2[] t) => t == null ? "-" : $"x {t.Min(u => u.x):0.##}..{t.Max(u => u.x):0.##} y {t.Min(u => u.y):0.##}..{t.Max(u => u.y):0.##}";

    static void RunMesh(AssetDatabase db, string[] args)
    {
        if (args[0] == "mesh") { CheckMesh(db, db.Res[args[1]], true, args.Length > 2 ? args[2] : null); return; }
        // meshall: sample many
        int ok = 0, fail = 0; var rnd = new Random(1);
        foreach (var r in db.Res.Values.Where(r => r.ResType == MeshSet.ResType).OrderBy(_ => rnd.Next()).Take(int.Parse(args[1])))
        {
            try { var e = CheckMesh(db, r, false); if (e == null) ok++; else { if (fail++ < 15) Console.WriteLine($"{r.Name}: {e}"); } }
            catch (Exception ex) { if (fail++ < 15) Console.WriteLine($"{r.Name}: {ex.GetType().Name} {ex.Message} {ex.StackTrace.Split('\n')[0]}"); }
        }
        Console.WriteLine($"meshes ok {ok} fail {fail}");
    }
}
