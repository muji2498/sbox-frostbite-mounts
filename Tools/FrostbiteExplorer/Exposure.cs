using System;
using System.IO;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>exposure {file} - each listed level's tonemap: middle grey, exposure limits, method.</summary>
    static void RunExposure(AssetDatabase db, string file)
    {
        foreach (var name in File.ReadAllLines(file).Where(l => l.Length > 0))
        {
            try
            {
                var e = Frostbite.Levels.LevelReader.Read(db, name).Environment;
                Console.WriteLine(e is null ? $"{name}: none" : $"{name[(name.LastIndexOf('/') + 1)..],-24} grey {e.MiddleGray} min {e.MinExposure} max {e.MaxExposure} method {e.TonemapMethod}");
            }
            catch (Exception x) { Console.WriteLine($"{name}: FAILED {x.Message}"); }
        }
    }
}
