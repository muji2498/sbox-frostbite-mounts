using System;
using System.Linq;
using System.Collections.Generic;
using Frostbite;
using Frostbite.Ebx;

static partial class Program
{
    /// <summary>envs {level} - the level's visual environments: driven or not, priority, visibility, and their components' key settings.</summary>
    static void RunEnvs(AssetDatabase db, string level)
    {
        var lr = Frostbite.Levels.LevelReader.Read(db, level);
        Console.WriteLine($"applied: {lr.Environment}");
        foreach (var (name, driven) in lr.EnvironmentSources)
        {
            var bp = db.GetPartition(name);
            var entity = bp?.Objects.FirstOrDefault(o => o.Type == "VisualEnvironmentEntityData");
            Console.WriteLine($"== {name} driven={driven} enabled={entity?["Enabled"]} priority={entity?["Priority"]} visibility={entity?["Visibility"]}");
            foreach (var c in bp?.Objects.Where(o => o.Type.EndsWith("ComponentData")) ?? Enumerable.Empty<EbxObject>())
            {
                var keys = new[] { "Enable", "Start", "End", "FogColor", "HeightFogEnable", "HeightFogAltitude", "HeightFogDepth", "Color", "Opacity", "Exponent", "Scale",
                    "Brightness", "Contrast", "Saturation", "Hue", "ColorGradingEnable", "ColorGradingTexture", "Shader", "MiddleGray", "MinExposure", "MaxExposure",
                    "TonemapMethod", "SunColor", "SkyColor", "GroundColor", "Realm", "CurveCoefficients", "FogDistanceMultiplier", "Transparency" };
                var vals = keys.Where(k => c.Fields.ContainsKey(k)).Select(k => $"{k}={EnvFmt(c[k])}");
                Console.WriteLine($"   {c.Type}: {string.Join(" ", vals)}");
            }
        }
    }

    static string EnvFmt(object v) => v switch
    {
        EbxObject o when o.Fields.ContainsKey("x") => $"({o["x"]},{o["y"]},{o["z"]}{(o.Fields.ContainsKey("w") ? "," + o["w"] : "")})",
        EbxPointer { External: { } x } => $"ext:{x.FileGuid}",
        _ => v?.ToString() ?? "null",
    };
}
static partial class Program
{
    /// <summary>texmean {texture...} - each texture's mean colour.</summary>
    static void RunTexMean(AssetDatabase db, string[] names)
    {
        foreach (var n in names)
        {
            var h = db.ReadTexture(db.Res[n]);
            Console.WriteLine($"{n}: {Frostbite.Resources.TextureStats.Mean(h, db.GetChunkData(h.ChunkId))}");
        }
    }
}
static partial class Program
{
    /// <summary>envscan - every level: its terrain ground pick (mean colour) and its applied fog, vignette and colour correction.</summary>
    static void RunEnvScan(AssetDatabase db)
    {
        foreach (var level in Frostbite.Levels.LevelReader.FindLevels(db).OrderBy(x => x))
        {
            try
            {
                var lr = Frostbite.Levels.LevelReader.Read(db, level);
                var e = lr.Environment;
                string ground = "-";
                if (lr.Terrain != null)
                {
                    var s = Frostbite.Levels.TerrainReader.SurfaceTextures(db, lr.Terrain, level);
                    string M(string t) { if (t == null || !db.Res.TryGetValue(t, out var r)) return "?"; var h = db.ReadTexture(r); if (Frostbite.Resources.TextureStats.Mean(h, db.GetChunkData(h.ChunkId)) is not { } m) return "?"; return $"({m.R:0.00},{m.G:0.00},{m.B:0.00})"; }
                    ground = $"{s.Color?.Split('/').Last()} {M(s.Color)} steep {s.SteepColor?.Split('/').Last()} {M(s.SteepColor)}";
                }
                string env = e == null ? "no env" :
                    $"fog {(e.FogEnabled ? $"{e.FogStart:0}-{e.FogEnd:0} {e.FogColor} max {e.FogMaxOpacity}{(e.HeightFogEnabled ? $" h {e.HeightFogAltitude:0}/{e.HeightFogDepth:0}" : "")}" : "off")}"
                    + $" | vig {(e.HasVignette ? $"{e.VignetteColor} {e.VignetteOpacity}" : "off")} | grade {(e.ColorGradingTexture != null ? "yes" : "no")} sat {e.Saturation.x} | base {e.Sources.FirstOrDefault()?.Split('/').Last()}{(e.Sources.Count > 1 ? " + " + string.Join(" + ", e.Sources.Skip(1).Select(x => x?.Split('/').Last())) : "")}";
                Console.WriteLine($"{level}\n    ground {ground}\n    {env}");
            }
            catch (Exception ex) { Console.WriteLine($"{level}: FAILED {ex.Message}"); }
        }
    }
}
static partial class Program
{
    /// <summary>objtypes {prefix} {pattern} - objects whose type matches, in every partition under a name prefix.</summary>
    static void RunObjTypes(AssetDatabase db, string prefix, string pattern)
    {
        var rx = new System.Text.RegularExpressions.Regex(pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var counts = new Dictionary<string, int>();
        foreach (var name in db.Ebx.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            EbxPartition p;
            try { p = db.GetPartition(name); } catch { continue; }
            if (p == null) continue;
            foreach (var o in p.Objects.Where(o => rx.IsMatch(o.Type)))
            {
                counts[o.Type] = counts.GetValueOrDefault(o.Type) + 1;
                if (counts[o.Type] <= 4) Console.WriteLine($"{o.Type} in {name}");
            }
        }
        foreach (var kv in counts) Console.WriteLine($"{kv.Value,5} {kv.Key}");
    }
}
static partial class Program
{
    /// <summary>meshat {level} {pattern} - where the level places meshes whose name matches.</summary>
    static void RunMeshAt(AssetDatabase db, string level, string pattern)
    {
        var lr = Frostbite.Levels.LevelReader.Read(db, level);
        foreach (var m in lr.Meshes.Where(m => m.Mesh.Contains(pattern, StringComparison.OrdinalIgnoreCase)).Take(20))
            Console.WriteLine($"{m.Mesh.Split('/').Last()} at {m.Transform.Translation}");
    }
}
static partial class Program
{
    /// <summary>waters {level...} - each level's water boxes: centre, size, surface height, shader.</summary>
    static void RunWaters(AssetDatabase db, string[] levels)
    {
        foreach (var level in levels)
        {
            var lr = Frostbite.Levels.LevelReader.Read(db, level);
            Console.WriteLine($"{level}: {lr.Waters.Count} (world {lr.WorldSize})");
            foreach (var w in lr.Waters)
            {
                var m = w.Transform;
                var r = new Vector3(m.M11, m.M12, m.M13).Length; var u = new Vector3(m.M21, m.M22, m.M23).Length; var f = new Vector3(m.M31, m.M32, m.M33).Length;
                Console.WriteLine($"   at {m.Translation} size {r:0} x {f:0} deep {u:0} surface {m.M42 + m.M22 * 0.5f:0.0} switch {w.Enabled} waves {w.Waves} {w.Shader?.Split('/').Last()}");
            }
        }
    }
}
