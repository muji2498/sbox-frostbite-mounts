using System.Collections.Generic;
using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>terrlayers {level} - the terrain's layer-combination shaders: their layer ids and textures.</summary>
    static void RunTerrLayers(AssetDatabase db, string level)
    {
        var lv = Frostbite.Levels.LevelReader.Read(db, level);
        Console.WriteLine($"terrain {lv.Terrain}");
        var terrain = db.GetPartition(lv.Terrain)?.Root;
        var res = db.ResByRid[(ulong)terrain["TerrainLayerCombinationsResource"]];
        Frostbite.Fb2013.LevelShaderDatabases.Of(db).Load($"{level}/shaderdb");
        var text = System.Text.Encoding.ASCII.GetString(db.GetResData(res));
        var counts = new System.Collections.Generic.Dictionary<string, int>();
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"[ -~]{8,}"))
        {
            var tex = Frostbite.Fb2013.LevelShaderDatabases.Of(db).ShaderTextures(m.Value);
            if (tex.Count == 0) { Console.WriteLine($"  (no textures) {m.Value}"); continue; }
            Console.WriteLine($"{m.Value}\n    {string.Join(" ", tex)}");
        }
        var sdb = Frostbite.Fb2013.ShaderDatabase.Read(db.GetResData(db.Res[$"{level}/shaderdb"]));
        var all = new System.Collections.Generic.Dictionary<string, int>();
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"[ -~]{8,}"))
            if (sdb.Textures.TryGetValue(Frostbite.Fb2013.ShaderDatabase.Hash(m.Value), out var ts))
                foreach (var t in ts.Distinct()) all[t] = (all.TryGetValue(t, out var n0) ? n0 : 0) + 1;
        foreach (var kv in all.OrderByDescending(k => k.Value)) Console.WriteLine($"  {kv.Value,3} {(sdb.Shared.Contains(kv.Key) ? "shared" : "      ")} {kv.Key}");
        Console.WriteLine($"Selected: {Frostbite.Levels.TerrainReader.SurfaceTextures(db, lv.Terrain, level)}");
    }
}
