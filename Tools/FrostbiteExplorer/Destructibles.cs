using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>destructibles {level} - the props whose pieces change as they're damaged (see LevelDestructible), by mesh.</summary>
    static void RunDestructibles(AssetDatabase db, string level)
    {
        var reader = Frostbite.Levels.LevelReader.Read(db, level);
        foreach (var g in reader.Meshes.Where(m => m.Destructible >= 0).GroupBy(m => m.Mesh).OrderBy(g => g.Key))
        {
            var d = reader.Destructibles[g.First().Destructible];
            Console.WriteLine($"{g.Count()}x {g.Key}: {d.Pieces.Length} pieces, parts {string.Join(",", d.Parts.Order())}");
            foreach (var p in d.Pieces.Where(p => p.States.Length > 1 && !p.Fragile))
                Console.WriteLine("   " + string.Join("  ->  ", p.States.Select(s => $"h{s.Health} part {s.Part}{(s.Effects.Length > 0 ? " +" + string.Join(",", s.Effects.Select(e => e.Effect.Split('/').Last())) : "")}")));
        }
    }
}
