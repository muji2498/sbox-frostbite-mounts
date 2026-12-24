using System;
using System.Linq;
using Frostbite;
using Frostbite.Levels;

static partial class Program
{
    /// <summary>structures [level...] - the buildings and walls that come apart in each level listed, or in every level: how many there
    /// are of each, the pieces they're in, what holds those together, and what's left of them.</summary>
    static void RunStructures(AssetDatabase db, string[] levels)
    {
        if (db.Formats.Structures is null) { Console.WriteLine("How this game's buildings come apart isn't read."); return; }
        foreach (var name in levels.Length > 0 ? levels : LevelReader.FindLevels(db).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray())
        {
            try
            {
                var level = LevelReader.Read(db, name);
                var placed = level.Meshes.Where(m => m.Structure >= 0).GroupBy(m => (m.Mesh, m.Structure)).OrderByDescending(g => g.Count()).ToList();
                if (placed.Count == 0) { if (levels.Length > 0) Console.WriteLine($"{name}: none"); continue; }
                Console.WriteLine($"{name}: {placed.Sum(g => g.Count())} of {placed.Count} kinds, "
                    + $"{level.Meshes.Count(m => m.Fixture is not null)} of {level.Meshes.Count} placed meshes would go with a wall they were on");
                foreach (var kind in placed)
                {
                    var structure = level.Structures[kind.Key.Structure];
                    var pieces = structure.Pieces;
                    var lumps = structure.Debris.Where(d => d is not null).Select(d => $"{d.Mesh[(d.Mesh.LastIndexOf('/') + 1)..]} ({d.Parts}, {d.Lifetime:0} s)");
                    Console.WriteLine($"  {kind.Count()} x {kind.Key.Mesh}: {pieces.Length} pieces ({pieces.Count(p => p.Fixed)} fixed, {pieces.Count(p => p.Fragile)} fragile, "
                        + $"{pieces.Count(p => p.TakesAlong)} take what's on them along), {structure.Links.Length} links, "
                        + $"health {string.Join("/", pieces.Where(p => !p.Fixed).Select(p => p.Health).Distinct().Order())}, "
                        + $"{pieces.SelectMany(p => p.Effects).Select(e => e.Effect).Distinct().Count()} effects, {pieces.Sum(p => p.Leaves.Length)} leave something"
                        + (structure.Debris.Length > 0 ? $", rubble {string.Join(", ", lumps)}" : ""));
                }
                foreach (var warning in level.Warnings.Where(w => w.Contains("comes apart"))) Console.WriteLine($"  {warning}");
            }
            catch (Exception x) { Console.WriteLine($"{name}: FAILED {x.Message}"); }
        }
    }
}
