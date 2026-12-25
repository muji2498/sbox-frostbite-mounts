using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Frostbite;
using Frostbite.Dxbc;
using Frostbite.Levels;

static partial class Program
{
    /// <summary>terraindecals [level...] - what's drawn over the ground of each level listed, or of every map: whether laying it
    /// there keeps its area, and what fails of the shaders it's drawn with.</summary>
    static void RunTerrainDecals(AssetDatabase db, string[] levels)
    {
        foreach (var name in levels.Length > 0 ? levels : LevelReader.FindLevels(db).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray())
        {
            try
            {
                var level = LevelReader.Read(db, name);
                if (level.Terrain is null || db.Formats.TerrainDecals?.Read(db, level.Terrain) is not { } decals) { Console.WriteLine($"{name}: none"); continue; }
                var drape = new TerrainDrape(TerrainReader.Read(db, level.Terrain));
                db.Formats.Materials.LoadShaders(db, name);
                Console.WriteLine($"{name}: near ones reach {decals.Reach:0} m");
                Print("flat", decals.Flat, drape.Lay, db.Formats.Materials.DecalPass);
                Print("near", decals.Near, drape.Settle, db.Formats.Materials.DecalPass);
                Print("water", decals.Water, w => drape.Fill(w, out _), db.Formats.Materials.WaterPass);
            }
            catch (Exception x) { Console.WriteLine($"{name}: FAILED {x.Message}"); }
        }

        void Print(string set, IReadOnlyList<TerrainDecal> list, Func<TerrainDecal, TerrainDecal> lay, Func<AssetDatabase, string, SurfacePass> pass)
        {
            var watch = Stopwatch.StartNew();
            var laid = list.Select(lay).ToList();
            double ms = watch.Elapsed.TotalMilliseconds, area = list.Sum(Area);
            var shaders = list.Select(d => d.Shader).Distinct().ToList();
            Console.WriteLine($"  {set}: {list.Sum(Triangles)} triangles laid as {laid.Sum(Triangles)} in {ms:0} ms, area kept {(area > 0 ? laid.Sum(Area) / area : 1):0.0000}; {shaders.Count} shaders");
            foreach (var shader in shaders)
            {
                string why = "no pass";
                if (pass(db, shader) is { } p && GBufferProgram.Translate(p, _ => null, null, null, out why) is not null) continue;
                Console.WriteLine($"    {shader}: {why}, {list.Where(d => d.Shader == shader).Sum(Triangles)} triangles");
            }
        }

        static int Triangles(TerrainDecal decal) => decal.Indices.Length / 3;

        // Seen from above.
        static double Area(TerrainDecal decal)
        {
            double sum = 0;
            for (int i = 0; i + 2 < decal.Indices.Length; i += 3)
            {
                var (a, b, c) = (decal.Vertices[decal.Indices[i]].Position, decal.Vertices[decal.Indices[i + 1]].Position, decal.Vertices[decal.Indices[i + 2]].Position);
                sum += Math.Abs((double)(b.x - a.x) * (c.z - a.z) - (double)(c.x - a.x) * (b.z - a.z)) / 2;
            }
            return sum;
        }
    }
}
