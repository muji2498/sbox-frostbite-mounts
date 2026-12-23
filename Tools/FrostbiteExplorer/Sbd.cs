using System;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
using Frostbite.Resources;
static partial class Program
{
    static void RunSbd(AssetDatabase db, string[] args)
    {
        var meshName = args[1];
        var res = db.Res[meshName + "_mesh/blocks"];
        var depot = ShaderBlockDepot.Read(db.GetResData(res), res.ResMeta);
        var ms = db.ReadMeshSet(db.Res[meshName]);
        Console.WriteLine($"depot lods {depot.LodCount}, mesh lods {ms.Lods.Count}");
        var lod = ms.Lods[0];
        for (int i = 0; i < lod.Sections.Count; i++)
        {
            Console.WriteLine($" section {i} [{lod.Sections[i].MaterialName}]");
            foreach (var p in depot.GetTextureParams(0, i))
            {
                var g = p.TextureGuid;
                Console.WriteLine($"   tex {p.NameHash:X8} {g} chunk? {db.Chunks.ContainsKey(g)}");
            }
            foreach (var p in depot.GetParams(0, i).Take(6)) Console.WriteLine($"   param {p.NameHash:X8} type {p.TypeHash:X8} {(p.IsVector ? string.Join(",", p.Vector) : BitConverter.ToString(p.Value))}");
        }
        // find texture ebx with that file guid among names in same folder
        var guids = Enumerable.Range(0, lod.Sections.Count).SelectMany(i => depot.GetTextureParams(0, i)).Select(p => p.TextureGuid).ToHashSet();
        var folder = meshName.Substring(0, meshName.LastIndexOf('/'));
        int scanned = 0;
        Console.WriteLine("tex ebx with matching res: " + db.Ebx.Values.Count(e => db.Res.TryGetValue(e.Name, out var r) && db.IsTexture(r)));
        foreach (var e in db.Ebx.Keys.Where(k => k.StartsWith(folder)).Take(30)) Console.WriteLine("  ebx in folder: " + e);
        foreach (var e in db.Ebx.Values.Where(e => db.Res.TryGetValue(e.Name, out var r) && db.IsTexture(r)))
        {
            if (++scanned > 20000) break;
            try { var rd = new EbxReader(db.GetEbxData(e)); if (guids.Contains(rd.FileGuid) || rd.ReadPartition().Objects.Any(o => guids.Contains(o.InstanceGuid))) Console.WriteLine($"  file guid match {rd.FileGuid} => {e.Name}"); } catch { }
        }
    }
}
