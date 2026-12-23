using System;
using System.Linq;
using System.Collections.Generic;
using Frostbite.Dxbc;
using Frostbite;
using Frostbite.Fb2013;
using Frostbite.Resources;

static partial class Program
{
    /// <summary>sdbrecipe {res} {graph|@all} - the colour recipe probed from a graph's main pass.
    /// sdbglow {res} {graph|@all} - the glow probed from a graph's emission pass.</summary>
    static void RunSdbRecipe(AssetDatabase db, string res, string[] graphs, bool glow = false)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var sdb = ShaderDatabase.Read(db.GetResData(db.Res[res]));
        Console.WriteLine($"read in {watch.ElapsedMilliseconds} ms: {sdb.Passes.Count} main passes, {sdb.Emissions.Count} emission passes of {sdb.Textures.Count} graphs");
        var stats = new Dictionary<string, SurfaceTexture>();
        SurfaceTexture Info(string name)
        {
            if (stats.TryGetValue(name, out var known)) return known;
            SurfaceTexture info = null;
            try
            {
                if (db.Res.TryGetValue(name, out var r) && db.ReadTexture(r) is { } h && TextureDecoder.Stats(h, db.GetChunkData(h.ChunkId)) is { } s)
                    info = new SurfaceTexture(s.Mean, s.Deviation, h.IsSrgb);
            }
            catch { }
            return stats[name] = info;
        }
        var passes = glow ? sdb.Emissions : sdb.Passes;
        var hashes = graphs.Length == 1 && graphs[0] == "@all" ? passes.Keys.ToList() : graphs.Select(ShaderDatabase.Hash).ToList();


        var names = new Dictionary<uint, string>();
        foreach (var n in db.Ebx.Keys) names.TryAdd(ShaderDatabase.Hash(n), n);
        if (graphs.Length == 1 && graphs[0] != "@all") ShaderRecipe.Trace = Console.WriteLine;
        int ok = 0;
        watch.Restart();
        foreach (var h in hashes)
        {
            var label = graphs.FirstOrDefault(g => ShaderDatabase.Hash(g) == h) ?? names.GetValueOrDefault(h) ?? h.ToString("X8");
            if (!passes.TryGetValue(h, out var pass)) { Console.WriteLine($"{label}: no {(glow ? "emission" : "main")} pass"); continue; }
            var recipe = glow ? ShaderRecipe.ProbeEmission(pass, Info, null, out var why) : ShaderRecipe.Probe(pass, Info, null, out why);
            if (recipe != null) ok++;
            Console.WriteLine($"{label}: {why}\n   {recipe?.ToString() ?? "-"}");
        }
        Console.WriteLine($"{ok}/{hashes.Count} probed in {watch.ElapsedMilliseconds} ms");
    }
}
