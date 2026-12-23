using System;
using System.IO;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>surfaces {file} - the terrain surface each listed level's ground is drawn with.</summary>
    static void RunSurfaces(AssetDatabase db, string file)
    {
        foreach (var level in File.ReadAllLines(file).Where(l => l.Length > 0))
        {
            try
            {
                var lr = Frostbite.Levels.LevelReader.Read(db, level);
                Console.WriteLine(lr.Terrain is null ? $"{level}: no terrain" : $"{level}: {Frostbite.Levels.TerrainReader.SurfaceTextures(db, lr.Terrain, level)}");
            }
            catch (Exception x) { Console.WriteLine($"{level}: FAILED {x.Message}"); }
        }
    }
}
