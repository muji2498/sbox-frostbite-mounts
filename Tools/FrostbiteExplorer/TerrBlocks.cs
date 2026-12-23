using System;
using System.Linq;
using Frostbite;
using Frostbite.Resources;
static partial class Program
{
    /// <summary>terrblocks {terrain} - each terrain layer combination shader's block depot: its textures and vectors.</summary>
    static void RunTerrBlocks(AssetDatabase db, string terrain)
    {
        var prefix = terrain.ToLowerInvariant() + "__";
        var counts = new System.Collections.Generic.Dictionary<string, int>();
        int shown = 0;
        foreach (var name in db.Res.Keys.Where(k => k.StartsWith(prefix) && k.EndsWith("_graph/blocks")).OrderBy(k => k))
        {
            var res = db.Res[name];
            var depot = ShaderBlockDepot.Read(db.GetResData(res), res.ResMeta);
            var textures = depot.AllParameters.Where(p => p.IsTexture).Select(p => db.TextureByInstanceGuid.TryGetValue(p.TextureGuid, out var t) ? t : p.TextureGuid.ToString()).Distinct().ToList();
            foreach (var t in textures) counts[t] = (counts.TryGetValue(t, out var c0) ? c0 : 0) + 1;
            if (shown++ < 6 || name.Contains("259m_259v") || name.Contains("256m_256d") || name.Contains("111m_111v"))
            {
                Console.WriteLine(name[prefix.Length..]);
                foreach (var p in depot.AllParameters) Console.WriteLine($"   {p.NameHash:X8} {p.TypeHash:X8} {(p.IsTexture ? (db.TextureByInstanceGuid.TryGetValue(p.TextureGuid, out var t) ? t : p.TextureGuid.ToString()) : p.IsVector ? string.Join(",", p.Vector.Select(v => v.ToString("0.###"))) : $"type {p.TypeHash:X8} {p.Value.Length} bytes")}");
            }
        }
        Console.WriteLine("textures by how many combinations use them:");
        foreach (var kv in counts.OrderByDescending(k => k.Value)) Console.WriteLine($"  {kv.Value,4} {kv.Key}");
    }
}
