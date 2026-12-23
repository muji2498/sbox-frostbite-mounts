using System;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;

static partial class Program
{
    /// <summary>meshvars {variation db} {mesh} - each of the database's entries for a mesh: its variation hash and each
    /// material's texture and shader vector parameters, its material variation's included.</summary>
    static void RunMeshVars(AssetDatabase db, string database, string mesh)
    {
        var meshGuid = db.Ebx.ContainsKey(mesh) ? db.GetPartition(mesh).FileGuid : Guid.Empty;
        var part = db.GetPartition(database);
        void Vectors(string label, EbxObject owner)
        {
            if (owner?["Shader"] is not EbxObject shader) return;
            foreach (var p in shader.GetArray("VectorParameters").Select(EbxObject.From))
                if (p?["ParameterName"] is string name && p["Value"] is EbxObject v)
                    Console.WriteLine($"      {label} {name} = {v["x"]},{v["y"]},{v["z"]},{v["w"]}");
        }
        foreach (var e in (part.Root?.GetArray("Entries") ?? new()).Select(EbxObject.From))
        {
            if (e?["Mesh"] is not EbxPointer { External: { } ext } || ext.FileGuid != meshGuid) continue;
            Console.WriteLine($"entry variation {Convert.ToInt64(e["VariationAssetNameHash"] ?? 0) & 0xffffffff:X8}");
            int i = 0;
            foreach (var mat in e.GetArray("Materials").Select(EbxObject.From))
            {
                Console.WriteLine($"   material {i++}: variation {(mat?["MaterialVariation"] is EbxPointer mv ? (mv.External is { } x ? db.ResolveFileGuid(x.FileGuid, "") + " / " + x.ClassGuid : "internal") : "none")}");
                foreach (var p in mat.GetArray("TextureParameters").Select(EbxObject.From))
                    if (p?["ParameterName"] is string n && p["Value"] is EbxPointer { External: { } t }) Console.WriteLine($"      texture {n} = {db.ResolveFileGuid(t.FileGuid, "")}");
                if (mat?["MaterialVariation"] is EbxPointer { Internal: { } inner }) Vectors("variation", inner);
                if (mat?["MaterialVariation"] is EbxPointer { External: { } mvx } && db.ResolveFileGuid(mvx.FileGuid, "") is { } mvName)
                {
                    var mvPart = db.GetPartition(mvName);
                    var o = mvPart.Objects.FirstOrDefault(x => x.InstanceGuid == mvx.ClassGuid);
                    Vectors("variation", o);
                }
            }
        }
    }
}
