using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    // What a mesh's asset imports, and which of those are textures.
    static void RunMeshTex(AssetDatabase db, string mesh)
    {
        var reader = new Frostbite.Ebx.EbxReader(db.GetEbxData(mesh));
        foreach (var i in reader.Imports.Select(i => i.FileGuid).Distinct())
        {
            var name = db.ResolveFileGuid(i);
            bool tex = name != null && db.Res.TryGetValue(name, out var r) && db.IsTexture(r);
            Console.WriteLine($"{(tex ? "TEX " : "    ")}{name ?? i.ToString()}");
        }
    }
}
