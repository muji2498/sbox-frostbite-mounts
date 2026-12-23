using System;
using System.Linq;
using Frostbite;
using Frostbite.Resources;
static partial class Program
{
    // section names of a mesh and the textures that live near it
    static void RunNear(AssetDatabase db, string mesh)
    {
        var ms = db.ReadMeshSet(db.Res[mesh]);
        Console.WriteLine("sections: " + string.Join(" | ", ms.Lods[0].Sections.Select(s => s.MaterialName)));
        var folder = mesh[..mesh.LastIndexOf('/')];
        var parent = folder.Contains('/') ? folder[..folder.LastIndexOf('/')] : folder;
        foreach (var r in db.Res.Values.Where(r => db.IsTexture(r) && (r.Name.StartsWith(folder + "/") || r.Name.StartsWith(parent + "/textures/") || r.Name.StartsWith(parent + "/t_"))).Take(40))
        {
            var t = db.ReadTexture(r);
            Console.WriteLine($"  {r.Name}  {t.FormatName} pf{t.PixelFormat}");
        }
    }
}
