using System;
using System.Diagnostics;
using System.Linq;
using Frostbite;
using Frostbite.Levels;
static partial class Program
{
    /// <summary>levelread {level} [mesh filter] - what the level reader places; with a filter, every placed mesh whose name holds it.</summary>
    static void RunLevelRead(AssetDatabase db, string name, string filter)
    {
        var sw = Stopwatch.StartNew();
        var level = LevelReader.Read(db, name);
        Console.WriteLine($"sounds: {level.SpotSounds.Count} spots, {level.SoundAreas.Count} areas");
        foreach (var g in level.SpotSounds.GroupBy(x => x.Sound)) Console.WriteLine($"  spot x{g.Count()} {g.Key} first at {g.First().Position}");
        foreach (var a in level.SoundAreas) Console.WriteLine($"  area {a.Sound} fade {a.FadeWidth} shapes {a.Shapes.Count} ({string.Join(", ", a.Shapes.Select(x => $"{x.Outline.Length} pts h {x.Height} at {x.Outline[0]}"))})");
        Console.WriteLine($"terrain {level.Terrain} at {level.TerrainTransform.Translation}");
        foreach (var (n, d) in level.EnvironmentSources) Console.WriteLine($"  ve {n}{(d ? " (driven)" : "")}");
        foreach (var i in level.Interiors)
            Console.WriteLine($"interior {i.Environment} [{string.Join(", ", i.Look.Overlaid)}] areas {i.Areas.Count} shapes {i.Areas.Sum(a => a.Shapes.Count)} fade {i.Areas[0].Fade} exp {i.Look.MinExposure:0.##}-{i.Look.MaxExposure:0.##} comp {i.Look.ExposureCompensation} sun {i.Look.SunColor} grade {i.Look.HdrColorGradingTexture ?? i.Look.ColorGradingTexture} at {string.Join("; ", i.Areas.SelectMany(a => a.Shapes).Select(x => x.Points is { } p ? $"outline {p[0]} of {p.Length} h {x.Height}" : x.Radius > 0 ? $"ball {x.World.Translation} r {x.Radius}" : $"box {x.World.Translation} {x.Extents}"))}");
        Console.WriteLine($"{level.Meshes.Count} meshes, {level.Meshes.Select(m => m.Mesh).Distinct().Count()} distinct, in {sw.ElapsedMilliseconds} ms");
        foreach (var w in level.Warnings) Console.WriteLine("  warn " + w);
        Console.WriteLine($"{level.Lights.Count} lights: {level.Lights.Count(l => l.Spot)} spots ({level.Lights.Count(l => l.Shadows)} shadowed), {level.Lights.Count(l => l.Enabled >= 0)} switched");
        foreach (var l in level.Lights.Where(l => l.Spot).Take(8)) Console.WriteLine($"  spot at {l.Transform.Translation} fwd <{l.Transform.M31:0.00},{l.Transform.M32:0.00},{l.Transform.M33:0.00}> up <{l.Transform.M21:0.00},{l.Transform.M22:0.00},{l.Transform.M23:0.00}> col {l.Color} r {l.Radius} cone {l.ConeInner}-{l.ConeOuter}");
        {
            var sp = level.Lights.Where(l => l.Spot).ToList(); if (sp.Count > 0) {
            float N(Vector3 v) => v.y / Math.Max(v.Length, 1e-6f);
            Console.WriteLine($"  spot axis y: fwd mean {sp.Average(l => N(new(l.Transform.M31, l.Transform.M32, l.Transform.M33))):0.00} down {sp.Count(l => N(new(l.Transform.M31, l.Transform.M32, l.Transform.M33)) < -0.7f)} up {sp.Count(l => N(new(l.Transform.M31, l.Transform.M32, l.Transform.M33)) > 0.7f)}; up mean {sp.Average(l => N(new(l.Transform.M21, l.Transform.M22, l.Transform.M23))):0.00} down {sp.Count(l => N(new(l.Transform.M21, l.Transform.M22, l.Transform.M23)) < -0.7f)} up {sp.Count(l => N(new(l.Transform.M21, l.Transform.M22, l.Transform.M23)) > 0.7f)}; right mean {sp.Average(l => N(new(l.Transform.M11, l.Transform.M12, l.Transform.M13))):0.00}"); }
        }
        foreach (var l in level.Lights.Where(l => !l.Spot).Take(4)) Console.WriteLine($"  point at {l.Transform.Translation} col {l.Color} r {l.Radius}");
        Console.WriteLine($"{level.Movers.Count} movers, {level.Meshes.Count(m => m.Mover >= 0)} meshes on them");
        for (int e = 0; e < level.Explosives.Count; e++) Console.WriteLine($"  explosive x{level.Meshes.Count(m => m.Explosive == e)} [{string.Join(",", level.Meshes.Where(m => m.Explosive == e).Select(m => m.Mesh.Split('/')[^1]).Distinct())}] {level.Explosives[e]}");
        Console.WriteLine($"{level.Doors.Count} doors, {level.Movers.Count(m => m.Door >= 0)} leaves");
        Console.WriteLine($"{level.AutomaticDoors.Count} automatic doors, {level.Movers.Count(m => m.Automatic >= 0)} leaves");
        foreach (var (d, i) in level.AutomaticDoors.Select((d, i) => (d, i))) Console.WriteLine($"  automatic door at {d.Boxes[0].World.Translation} boxes {string.Join(" ", d.Boxes.Select(b => $"{b.Extents}:t{b.Team}"))} on {d.Mover} closes after {d.CloseDelay} cycles {d.Cycles} sounds {d.OpenSound} | {d.CloseSound} leaves {string.Join(" ", level.Movers.Where(m => m.Automatic == i).Select(m => $"{m.Clips[0].Length}s {m.Clips[0].Pose(0).Translation}->{m.Clips[0].Pose(m.Clips[0].Length).Translation}"))} {string.Join(",", level.Meshes.Where(m => m.Mover >= 0 && level.Movers[m.Mover].Automatic == i).Select(m => m.Mesh.Split('/')[^1]).Distinct())}");
        foreach (var d in level.Doors.Take(3)) Console.WriteLine($"  door at {d.Handle} open {d.StartsOpen} {d.OpenText}/{d.CloseText} sounds {d.OpenSound} | {d.CloseSound} | {d.Sound} leaves {level.Movers.Count(m => m.Door == level.Doors.IndexOf(d))}");
        foreach (var m in level.Movers.Where(m => m.EngineSound != null || m.Clips.Any(c => c.OpenBefore)).Take(1)) Console.WriteLine($"  engine {m.EngineSound} open {m.Clips.Any(c => c.OpenBefore)}");
        foreach (var g in level.Movers.Select((m, i) => (m, i)).GroupBy(x => string.Join(",", level.Meshes.Where(m => m.Mover == x.i).Select(m => m.Mesh.Split('/')[^1]))))
            Console.WriteLine($"  mover x{g.Count()} [{g.Key}] shootable {g.First().m.Shootable} clips {string.Join(" | ", g.First().m.Clips.Select(c => $"{(c.Role != null ? c.Role + " " : "")}{(c.AutoStart ? "auto " : "")}{(c.Looping ? "loop " : "")}{c.Length}s {string.Join(" ", c.Parts.Select((p, i) => "tx ty tz rx ry rz".Split(' ')[i] + " " + string.Join(">", p.Select(k => k.Value.ToString("0.#")))))} start {c.StartPose.Translation}"))}");
        foreach (var kv in level.Skipped.OrderByDescending(k => k.Value).Take(70)) Console.WriteLine($"  skip {kv.Value,5} {kv.Key}");
        foreach (var kv in level.Skipped.Where(k => k.Key.Contains("not loaded"))) Console.WriteLine($"  {kv.Key}");
        foreach (var g in level.Meshes.GroupBy(m => m.Mesh).OrderByDescending(g => g.Count()).Take(10)) Console.WriteLine($"  {g.Count(),5} {g.Key}  e.g. {g.First().Transform.Translation}");
        if (filter != null) foreach (var g in level.Meshes.Where(m => m.Mesh.Contains(filter, StringComparison.OrdinalIgnoreCase)).GroupBy(m => m.Mesh)) Console.WriteLine($"  match {g.Count(),4} {g.Key}  e.g. {g.First().Transform.Translation} up <{g.First().Transform.M21:0.00}, {g.First().Transform.M22:0.00}, {g.First().Transform.M23:0.00}>");
        PrintOutliers(level);
        if (level.Environment is { } env) Console.WriteLine($"env tonemap {env.TonemapMethod} display {env.MapsLightToDisplay} {env.HdrColorGradingTexture} mg {env.MiddleGray} exp {env.MinExposure}-{env.MaxExposure} bloom {env.BloomScale} cc {env.HasColorCorrection} b {env.Brightness} c {env.Contrast} s {env.Saturation} hue {env.Hue} cube {env.ColorGradingTexture} vignette {env.VignetteOpacity} {env.VignetteColor} grain {env.FilmGrain} sky {env.PanoramicTexture} x{env.SkyBrightness} uv {env.PanoramicUV} fog {env.FogStart}-{env.FogEnd} {env.FogColor} height {env.HeightFogEnabled} {env.HeightFogAltitude} {env.HeightFogDepth}");
        foreach (var g in level.Effects.GroupBy(e => e.Effect).OrderByDescending(g => g.Count())) Console.WriteLine($"effect {g.Count(),4} {g.Key} auto {g.Count(e => e.AutoStart)}");
        foreach (var cp in level.CapturePoints)
            Console.WriteLine($"flag {cp.Label} {cp.GameMode} at {cp.Transform.Translation} team {cp.InitialTeam} radius {cp.Radius} area {cp.Area.Count} pts h {cp.AreaHeight} get {cp.TimeToGetControl}s lose {cp.TimeToLoseControl}s min {cp.MinPlayers}");
        Console.WriteLine($"factions {string.Join(",", level.TeamFactions)} flag looks {string.Join(" | ", level.FlagTextures.Select(t => t ?? "-"))}");
        Console.WriteLine($"environment {level.Environment} spawns {level.SpawnPoints.Count} ({string.Join(", ", level.SpawnPoints.GroupBy(s => s.GameMode ?? "-").Select(g => $"{g.Key} {g.Count()}"))})");
        var xs = level.Meshes.Select(m => m.Transform.Translation).ToList();
        Console.WriteLine($"bounds x {xs.Min(v=>v.x):F0}..{xs.Max(v=>v.x):F0} y {xs.Min(v=>v.y):F0}..{xs.Max(v=>v.y):F0} z {xs.Min(v=>v.z):F0}..{xs.Max(v=>v.z):F0}");
    }
}
static partial class Program
{
    static void PrintOutliers(LevelReader level)
    {
        foreach (var m in level.Meshes.Where(m => Math.Abs(m.Transform.Translation.x) > 2500 || Math.Abs(m.Transform.Translation.z) > 2500).GroupBy(m => m.Mesh).Take(15))
            Console.WriteLine($"  far {g(m)}");
        static string g(IGrouping<string, LevelMesh> m) => $"{m.Count()} {m.Key} {m.First().Transform.Translation}";
    }
}
static partial class Program
{
    static void RunLevelMesh(AssetDatabase db, string level, string mesh)
    {
        foreach (var m in LevelReader.Read(db, level).Meshes.Where(m => m.Mesh == mesh)) Console.WriteLine($"{m.Transform.Translation} enabled {m.Enabled} visible {m.Visible} anim {m.Animation} destructible {m.Destructible} breakable {m.Breakable} loose {m.Loose} values [{string.Join(",", m.ShaderValues ?? System.Array.Empty<int>())}]");
    }
}
