using System;
using System.IO;
using System.Linq;
using Frostbite;
using Frostbite.Levels;
static partial class Program
{
    /// <summary>probegrid {file} - the bounce probe grid each listed level's spawns give (cells across, along, up).</summary>
    static void RunProbeGrid(AssetDatabase db, string file)
    {
        foreach (var name in File.ReadAllLines(file).Where(l => l.Length > 0))
        {
            try
            {
                var spawns = LevelReader.Read(db, name).PlayerSpawns.Select(s => s.Translation).ToList();
                if (spawns.Count == 0) { Console.WriteLine($"{name}: no spawns"); continue; }
                double Cells(double metres, double spacing) => Math.Max(1, Math.Ceiling((metres + 2 * 2000 * 0.0254) / (spacing * 0.0254)));
                double nx = Cells(spawns.Max(s => s.x) - spawns.Min(s => s.x), 200), ny = Cells(spawns.Max(s => s.z) - spawns.Min(s => s.z), 200), nz = Cells(spawns.Max(s => s.y) - spawns.Min(s => s.y), 160);
                Console.WriteLine($"{name}: {nx} x {ny} x {nz} = {nx * ny * nz / 1e6:0.00} M cells");
            }
            catch (Exception e) { Console.WriteLine($"{name}: FAILED {e.Message}"); }
        }
    }
}
