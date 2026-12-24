using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Levels;

static partial class Program
{
    /// <summary>groundmaterials [level...] - what the ground of each level listed, or of every level, is made of where it's most
    /// detailed: how much of it is each of the game's materials, and the surface that one has.</summary>
    static void RunGroundMaterials(AssetDatabase db, string[] levels)
    {
        const int Across = 32; // places looked at along each side of a patch
        foreach (var name in levels.Length > 0 ? levels : LevelReader.FindLevels(db).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray())
        {
            try
            {
                var level = LevelReader.Read(db, name);
                if (level.Terrain is null || TerrainMaterials.Read(db, level.Terrain) is not { } materials) { Console.WriteLine($"{name}: none"); continue; }
                var patches = TerrainReader.Read(db, level.Terrain);
                int deepest = patches.Max(p => p.Depth);
                var uses = new Dictionary<int, int>();
                foreach (var patch in patches.Where(p => p.Depth == deepest))
                    for (int j = 0; j < Across; j++)
                        for (int i = 0; i < Across; i++)
                        {
                            int material = materials.At(patch.X + (i + 0.5f) / Across * patch.Size, patch.Z + (j + 0.5f) / Across * patch.Size);
                            uses[material] = uses.GetValueOrDefault(material) + 1;
                        }
                double all = uses.Values.Sum();
                Console.WriteLine($"{name}: {string.Join(", ", uses.OrderByDescending(u => u.Value).Select(u => $"{u.Key} ({SurfaceOf(u.Key)}) {u.Value / all:P1}"))}");
            }
            catch (Exception x) { Console.WriteLine($"{name}: FAILED {x.Message}"); }
        }

        string SurfaceOf(int material) => db.Conventions.MaterialSurfaces?.GetValueOrDefault(material) ?? "default";
    }
}
