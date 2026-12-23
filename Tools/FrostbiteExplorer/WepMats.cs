using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>wepmats {name part} - mesh sets whose name holds it: each section's textures, and whether each reads.</summary>
    static void RunWepMats(AssetDatabase db, string part)
    {
        var map = db.TextureByInstanceGuid;
        foreach (var n in db.Res.Keys.Where(n => n.Contains(part, StringComparison.OrdinalIgnoreCase)).Take(40)) Console.WriteLine("res " + n);
        foreach (var name in db.Res.Keys.Where(n => n.Contains(part, StringComparison.OrdinalIgnoreCase) && db.Res.ContainsKey(n + "_mesh/blocks")).OrderBy(n => n).Take(12))
        {
            Console.WriteLine($"== {name}");
            try
            {
                var ms = db.ReadMeshSet(db.Res[name]);
                var dres = db.Res[name + "_mesh/blocks"];
                var depot = Frostbite.Resources.ShaderBlockDepot.Read(db.GetResData(dres), dres.ResMeta);
                var lod = ms.Lods[0];
                for (int i = 0; i < lod.Sections.Count; i++)
                {
                    Console.WriteLine($" section {i} [{lod.Sections[i].MaterialName}]");
                    foreach (var p in depot.GetTextureParams(0, i))
                    {
                        string status;
                        if (!map.TryGetValue(p.TextureGuid, out var tn)) status = "UNRESOLVED guid";
                        else if (!db.Res.TryGetValue(tn, out var tr)) status = "no res";
                        else { try { var t = db.ReadTexture(tr); status = $"{t.FormatName} {t.Width}x{t.Height}"; } catch (Exception e) { status = "READ FAIL " + e.Message; } }
                        Console.WriteLine($"   {p.NameHash:X8} {tn ?? p.TextureGuid.ToString()} {status}");
                    }
                }
            }
            catch (Exception e) { Console.WriteLine(" fail " + e.Message); }
        }
    }
}
