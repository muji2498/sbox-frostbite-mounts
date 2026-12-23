using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    static void RunBounds(AssetDatabase db, string[] meshes)
    {
        foreach (var m in meshes)
        {
            var ms = db.ReadMeshSet(db.Res[m]); var lod = ms.Lods[0]; var buf = db.GetLodBuffer(lod);
            var mn = new Vector3(float.MaxValue); var mx = new Vector3(float.MinValue);
            foreach (var s in lod.Sections.Where(s => !string.IsNullOrEmpty(s.MaterialName) && s.VertexCount > 0))
            {
                var d = db.DecodeSection(buf, lod, s);
                foreach (var p in d.Positions) { mn = Vector3.Min(mn, p); mx = Vector3.Max(mx, p); }
                Console.WriteLine($"   section {s.MaterialName} verts {s.VertexCount} skinned {d.BoneIndices != null}");
            }
            Console.WriteLine($"{m.Split('/').Last(),-28} {ms.Type} min {V(mn)} max {V(mx)}");
        }
    }
}
