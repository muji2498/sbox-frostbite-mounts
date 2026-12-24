using System;
using System.Diagnostics;
using System.Linq;
using Frostbite;
using Frostbite.Levels;

static partial class Program
{
    /// <summary>bakedprobes [level...] - the light baked for each level listed, or for every map: its probe grids, whether their
    /// places and their inverses agree, how much of them is under cover, and the light they give there next to the sky's.</summary>
    static void RunBakedProbes(AssetDatabase db, string[] levels)
    {
        static float Average(Vector3 c) => (c.x + c.y + c.z) / 3;
        foreach (var name in levels.Length > 0 ? levels : LevelReader.FindLevels(db).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray())
        {
            try
            {
                var level = LevelReader.Read(db, name);
                foreach (var baked in level.BakedLights) Console.WriteLine($"{name}: priority {baked.Priority} {baked.Light} in {baked.Scene}");
                var watch = Stopwatch.StartNew();
                if (level.ReadBakedProbes() is not { } probes) { Console.WriteLine($"{name}: no baked probes"); continue; }
                double read = watch.Elapsed.TotalMilliseconds;

                float astray = probes.Grids.Max(g => g.Corners.Max(c => (g.World.Transform(g.Local.Transform(c)) - c).Length));
                var cells = probes.Grids.SelectMany(g => g.Cells.Select(c => g.Probes[c])).ToList();
                var light = cells.Where(p => p.Sky < 0.5f).Select(p => Average(p.Mean)).OrderBy(m => m).ToList();
                float At(double share) => light.Count == 0 ? 0 : light[(int)(share * (light.Count - 1))];
                // At a standing player's eyes.
                var spawns = level.PlayerSpawns.Select(s => probes.Sample(s.Translation + new Vector3(0, 1.7f, 0))).ToList();
                string sky = level.Environment is { } e ? $"{Average(e.SkyBoxSkyColor + e.SkyBoxGroundColor) / 2:0.000}" : "unknown";
                Console.WriteLine($"{name}: {probes.Grids.Count} grids, {cells.Count} cells, {(float)light.Count / cells.Count:0%} under cover; light there 5% {At(0.05):0.000} 50% {At(0.5):0.000} 95% {At(0.95):0.000} max {At(1):0.00}, the sky's {sky}; {spawns.Count(s => s?.Sky < 0.5f)} of {spawns.Count} spawns in them under cover, {spawns.Count(s => s?.Sky >= 0.5f)} open; corners {astray:0.000} m astray; read in {read:0} ms");
            }
            catch (Exception x) { Console.WriteLine($"{name}: FAILED {x.Message}"); }
        }
    }
}
