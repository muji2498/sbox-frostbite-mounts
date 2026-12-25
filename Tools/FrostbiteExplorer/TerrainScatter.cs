using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Frostbite;
using Frostbite.Dxbc;
using Frostbite.Levels;
using Frostbite.Resources;

static partial class Program
{
    /// <summary>terrainscatter [level...] - what's scattered over the ground of each level listed, or of every map: how much of it
    /// stands round some of its spawns, and what fails of the shaders it grows by and is drawn with.</summary>
    static void RunTerrainScatter(AssetDatabase db, string[] levels)
    {
        const int Spots = 3;
        foreach (var name in levels.Length > 0 ? levels : LevelReader.FindLevels(db).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray())
        {
            try
            {
                var level = LevelReader.Read(db, name);
                if (level.Terrain is null || TerrainScatterer.Read(db, level.Terrain, name, ScatterQuality.Ultra) is not { } scatterer) { Console.WriteLine($"{name}: none"); continue; }
                Console.WriteLine($"{name}: {scatterer.Meshes.Count} kinds, {scatterer.Unread} shaders of where they grow unread; {string.Join(", ", scatterer.Levels.Select(l => $"level {l} to {scatterer.ReachOf(l):0} m"))}");

                var spawns = level.PlayerSpawns.Select(s => s.Translation).ToList();
                for (int i = 0; i < Math.Min(Spots, spawns.Count); i++) Print(scatterer, spawns[i * spawns.Count / Math.Min(Spots, spawns.Count)]);
                foreach (var mesh in scatterer.Meshes.DistinctBy(m => (m.Mesh, m.Variation))) Check(mesh);
            }
            catch (Exception x) { Console.WriteLine($"{name}: FAILED {x.Message}"); }
        }

        // What's in the squares in reach of a place.
        static void Print(TerrainScatterer scatterer, Vector3 at)
        {
            var watch = Stopwatch.StartNew();
            int squares = 0;
            var stand = new Dictionary<string, int>();
            foreach (int level in scatterer.Levels)
            {
                float size = scatterer.SizeOf(level), reach = scatterer.ReachOf(level);
                int From(float v) => (int)MathF.Floor((v - reach) / size);
                int To(float v) => (int)MathF.Floor((v + reach) / size);
                for (int z = From(at.z - scatterer.Area.Z); z <= To(at.z - scatterer.Area.Z); z++)
                    for (int x = From(at.x - scatterer.Area.X); x <= To(at.x - scatterer.Area.X); x++, squares++)
                        foreach (var growth in scatterer.Grow(level, x, z))
                            stand[Path.GetFileName(growth.Mesh.Mesh)] = stand.GetValueOrDefault(Path.GetFileName(growth.Mesh.Mesh)) + growth.Places.Count;
            }
            Console.WriteLine($"  round {at.x:0} {at.z:0}: {stand.Values.Sum()} in {squares} squares in {watch.ElapsedMilliseconds} ms: {string.Join(", ", stand.OrderByDescending(s => s.Value).Take(4).Select(s => $"{s.Value} {s.Key}"))}");
        }

        void Check(ScatteredMesh mesh)
        {
            if (!db.Res.TryGetValue(mesh.Mesh, out var res) || db.ReadMeshSet(res) is not { } set) { Console.WriteLine($"    {mesh.Mesh}: no mesh"); return; }
            var materials = db.Formats.Materials.Open(db, mesh.Mesh, false, _ => { }, mesh.Variation);
            var sections = set.Lods[0].Sections;
            for (int i = 0; i < sections.Count; i++)
            {
                if (string.IsNullOrEmpty(sections[i].MaterialName)) continue;
                if (!materials.Shows(sections[i])) { Console.WriteLine($"    {Path.GetFileName(mesh.Mesh)} {i}: its shader never shows it"); continue; }
                string why = "no shader named";
                bool covers = false;
                var shader = materials.Shader(sections[i], i, false);
                if (shader is null) { shader = materials.Shader(sections[i], i, true); covers = true; }
                if (shader?.Read().Translate(_ => null, covers, out why) is null) Console.WriteLine($"    {Path.GetFileName(mesh.Mesh)} {i}: {why}");
            }
        }
    }
}
