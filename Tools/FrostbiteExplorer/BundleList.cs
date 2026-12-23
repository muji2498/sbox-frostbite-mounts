using System;
using System.Linq;
using Frostbite;
using Frostbite.Levels;
using System.Collections.Generic;

static partial class Program
{
    /// <summary>bundleebx {bundle name part} - the ebx each matching bundle contributed to the index (first listing wins).</summary>
    static void RunBundleEbx(AssetDatabase db, string part)
    {
        for (int i = 0; i < db.Bundles.Count; i++)
        {
            if (!db.Bundles[i].Contains(part, StringComparison.OrdinalIgnoreCase)) continue;
            var ebx = db.Ebx.Values.Where(e => e.BundleIndex == i).Select(e => e.Name).OrderBy(n => n).ToList();
            Console.WriteLine($"{db.Bundles[i]}: {ebx.Count} ebx");
            foreach (var n in ebx.Take(12)) Console.WriteLine("  " + n);
        }
    }
}

static partial class Program
{
    /// <summary>mvparams {mesh} - the level mesh variation databases' textures for each of a mesh's material ids, by parameter.</summary>
    static void RunMvParams(AssetDatabase db, string mesh)
    {
        for (int id = 0; id < 8; id++)
        {
            var t = Frostbite.Fb2013.MeshVariationIndex.Of(db).Textures(mesh, id, "levels/", "");
            if (t.Count == 0) continue;
            Console.WriteLine($"material {id}: " + string.Join("  ", t.Select(kv => $"{kv.Key}={kv.Value}")));
        }
    }
}

static partial class Program
{
    /// <summary>texsat {name part} [max] - mean colour saturation (see TextureStats) of matching _d/_c textures.</summary>
    static void RunTexSat(AssetDatabase db, string part, int max)
    {
        foreach (var r in db.Res.Values.Where(r => db.IsTexture(r) && r.Name.Contains(part)).Take(max))
        {
            try
            {
                var t = db.ReadTexture(r);
                var d = db.GetChunkData(t.ChunkId);
                var s = Frostbite.Resources.TextureStats.Saturation(t, d);
                var p = Frostbite.Resources.TextureStats.Purity(t, d);
                Console.WriteLine($"{s,6:0.00} {p,6:0.00} {(Frostbite.Resources.TextureStats.LooksLikeMask(t, d) ? "MASK" : Frostbite.Resources.TextureStats.PackedSnowOf(r.Name, t, d) is var ps and not Frostbite.Resources.TextureStats.PackedSnow.None ? "SNOW" : "    ")} {t.FormatName,-5} {Frostbite.Resources.TextureStats.Mean(t, d)} {r.Name}");
            }
            catch (Exception e) { Console.WriteLine($"  err {r.Name}: {e.Message}"); }
        }
    }
}

static partial class Program
{
    /// <summary>shaderdbfind {level} {text} - each of the level shader database's texture lists that names a texture containing text.</summary>
    static void RunShaderDbFind(AssetDatabase db, string level, string text)
    {
        var res = db.Res[$"{level}/shaderdb"];
        var sdb = Frostbite.Fb2013.ShaderDatabase.Read(db.GetResData(res));
        foreach (var (hash, list) in sdb.Textures)
        {
            if (!list.Any(t => t.Contains(text))) continue;
            Console.WriteLine($"{hash:X8}: {string.Join(", ", list.Where(t => !sdb.Shared.Contains(t)))}");
        }
    }
}

static partial class Program
{
    /// <summary>ridout {rid hex} {file} - write a res found by its resource id.</summary>
    static void RunRidOut(AssetDatabase db, string rid, string file)
    {
        var r = db.ResByRid[Convert.ToUInt64(rid, 16)];
        Console.WriteLine($"{r.Name} type {r.ResType:X8}");
        System.IO.File.WriteAllBytes(file, db.GetResData(r));
    }
}

static partial class Program
{
    /// <summary>terrainshaders {level} - the terrain's layer combination shaders (names in its layercombinations res) and their textures in any shaderdb.</summary>
    static void RunTerrainShaders(AssetDatabase db, string level)
    {
        var lr = LevelReader.Read(db, level);
        var terrain = db.GetPartition(lr.Terrain).Root;
        var combos = db.ResByRid[(ulong)terrain["TerrainLayerCombinationsResource"]];
        var bytes = db.GetResData(combos);
        var names = System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.ASCII.GetString(bytes), @"[ -~]{8,}").Select(m => m.Value).Distinct().ToList();
        Console.WriteLine($"{names.Count} names in {combos.Name}");
        var dbs = db.Res.Keys.Where(k => k.EndsWith("/shaderdb")).ToList();
        Console.WriteLine($"shader databases: {string.Join(", ", dbs.Where(d => d.Contains(level.Split('/')[^1]) || d.Contains("terrain")))}");
        var found = new Dictionary<uint, List<string>>();
        foreach (var d in dbs.Where(d => d.StartsWith(level)))
        {
            var sdb = Frostbite.Fb2013.ShaderDatabase.Read(db.GetResData(db.Res[d]));
            foreach (var n in names)
                if (sdb.Textures.TryGetValue(Frostbite.Fb2013.ShaderDatabase.Hash(n), out var t)) found[Frostbite.Fb2013.ShaderDatabase.Hash(n)] = t;
            Console.WriteLine($"{d}: {found.Count} of the terrain's shaders");
        }
        foreach (var g in found.Values.SelectMany(t => t).GroupBy(t => t).OrderByDescending(g => g.Count()).Take(6)) Console.WriteLine($"  {g.Count(),4} {g.Key}");
        // shaders of one layer: the token after the terrain's name lists layers as {n}M{x}, joined by _
        foreach (var n in names)
        {
            var m = System.Text.RegularExpressions.Regex.Match(n, @"__((?:\d+M[A-Z]*_?)+)__");
            if (!m.Success) continue;
            var layers = System.Text.RegularExpressions.Regex.Matches(m.Groups[1].Value, @"(\d+)M").Select(x => x.Groups[1].Value).Distinct().ToList();
            if (layers.Count != 1) continue;
            if (!found.TryGetValue(Frostbite.Fb2013.ShaderDatabase.Hash(n), out var t)) continue;
            Console.WriteLine($"  layer {layers[0]} ({m.Groups[1].Value}): {string.Join(", ", t)}");
        }
    }
}

static partial class Program
{
    /// <summary>levelenv {level} - the visual environment the level reader settles on, every property.</summary>
    static void RunLevelEnv(AssetDatabase db, string level)
    {
        var env = LevelReader.Read(db, level).Environment;
        if (env is null) { Console.WriteLine("no environment"); return; }
        foreach (var p in env.GetType().GetProperties())
            Console.WriteLine($"  {p.Name} = {p.GetValue(env)}");
    }
}
