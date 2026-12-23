using System;
using System.Linq;
using Frostbite;
using Frostbite.Levels;
static partial class Program
{
    /// <summary>modetypes {level} [mode ...] - the entities the level reader passes over in each game mode that not every mode has, and its flags.</summary>
    static void RunModeTypes(AssetDatabase db, string level, string[] modes)
    {
        if (modes.Length == 0) modes = LevelReader.GameModes(db, level).ToArray();
        var reads = modes.Select(m => (Mode: m, Level: LevelReader.Read(db, level, m))).ToList();
        foreach (var (mode, read) in reads)
        {
            Console.WriteLine($"## {mode}: flags {string.Join(" ", read.CapturePoints.Select(p => $"{p.Label}/{p.GameMode}/{p.Area.Count}"))}, {read.SpawnPoints.Count} spawns");
            foreach (var (type, count) in read.Skipped.OrderBy(k => k.Key))
                if (reads.Count == 1 || !reads.All(r => r.Level.Skipped.TryGetValue(type, out var n) && n == count)) Console.WriteLine($"   {count} {type}");
        }
    }

    /// <summary>modemap {level|all} [mode ...] - what each game mode puts on the map: its areas and markers by stage, with the box they span (metres). A marker the mode has to spare has a !.</summary>
    static void RunModeMap(AssetDatabase db, string which, string[] only)
    {
        foreach (var name in which == "all" ? LevelReader.FindLevels(db).OrderBy(n => n).ToList() : new() { which })
            foreach (var mode in only.Length > 0 ? LevelReader.GameModes(db, name).Where(only.Contains) : LevelReader.GameModes(db, name))
            {
                LevelReader level;
                try { level = LevelReader.Read(db, name, mode); } catch (Exception e) { Console.WriteLine($"## {name} {mode}: {e.Message}"); continue; }
                Console.WriteLine($"## {name.Split('/')[^1]} {mode}: {level.MapStages} stages, {level.MapAreas.Count} areas, {level.MapMarkers.Count} markers, {level.CapturePoints.Count} flags");
                foreach (var a in level.MapAreas) Console.WriteLine($"   area s{a.Stage} t{a.Team}{(a.Restricted ? " restricted" : "")} {a.Points.Length} points x {a.Points.Min(p => p.x):0}..{a.Points.Max(p => p.x):0} z {a.Points.Min(p => p.z):0}..{a.Points.Max(p => p.z):0}");
                foreach (var g in level.MapMarkers.GroupBy(m => (m.Prefab, m.Icon, m.Team, m.Stage)).OrderBy(g => g.Key))
                    Console.WriteLine($"   marker {g.Key.Prefab} icon {g.Key.Icon} t{g.Key.Team} s{g.Key.Stage}: {string.Join(" ", g.OrderBy(m => level.IsPlayed(m) ? 0 : 1).Take(12).Select(m => $"{(level.IsPlayed(m) ? "" : "!")}{m.Label ?? "-"}({m.Transform.Translation.x:0},{m.Transform.Translation.z:0})"))}{(g.Count() > 12 ? $" +{g.Count() - 12}" : "")}");
            }
    }
}
