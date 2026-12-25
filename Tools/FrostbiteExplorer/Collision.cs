using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Levels;
using Frostbite.Resources;

static partial class Program
{
    /// <summary>collision [level...] - what the objects of each level listed, or of every level, collide as: how many have the game's
    /// shapes, are passed through or aren't said to be either, and the shapes and materials there are for each role.</summary>
    static void RunCollision(AssetDatabase db, string[] levels)
    {
        if (db.Formats.Collision is not { } reader) { Console.WriteLine("This game's shapes aren't read."); return; }
        var read = new Dictionary<string, ObjectCollision>();
        foreach (var name in levels.Length > 0 ? levels : LevelReader.FindLevels(db).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray())
        {
            try
            {
                int shaped = 0, passed = 0, unknown = 0, empty = 0;
                var forms = new SortedDictionary<CollisionRole, Dictionary<CollisionForm, int>>();
                var triangles = new Dictionary<CollisionRole, int>();
                var surfaces = new Dictionary<string, int>();
                foreach (var mesh in LevelReader.Read(db, name).Meshes.Select(m => m.Mesh).Distinct())
                {
                    if (!read.TryGetValue(mesh, out var collision)) read[mesh] = collision = reader.Read(db, mesh);
                    if (collision is null) { unknown++; continue; }
                    if (collision.Bodies.Count == 0) { passed++; continue; }
                    if (collision.Bodies.All(b => b.Shapes.Count == 0)) { empty++; continue; }
                    shaped++;
                    foreach (var body in collision.Bodies)
                        foreach (var shape in body.Shapes)
                        {
                            if (!forms.TryGetValue(body.Role, out var counts)) forms[body.Role] = counts = new();
                            counts[shape.Form] = counts.GetValueOrDefault(shape.Form) + 1;
                            triangles[body.Role] = triangles.GetValueOrDefault(body.Role) + (shape.Indices?.Length ?? 0) / 3;
                            foreach (var material in shape.Materials)
                            {
                                var surface = db.Conventions.MaterialSurfaces?.GetValueOrDefault(MaterialGrid.MaterialOf(material)) ?? "default";
                                surfaces[surface] = surfaces.GetValueOrDefault(surface) + 1;
                            }
                        }
                }
                Console.WriteLine($"{name}: {shaped} objects with shapes, {passed} passed through, {unknown} unknown, {empty} with none read");
                foreach (var (role, counts) in forms)
                    Console.WriteLine($"  {role}: {string.Join(", ", counts.Select(c => $"{c.Value} {c.Key}"))}, {triangles[role]} triangles");
                double all = surfaces.Values.Sum();
                Console.WriteLine($"  {string.Join(", ", surfaces.OrderByDescending(s => s.Value).Select(s => $"{s.Key} {s.Value / all:P0}"))}");
            }
            catch (Exception x) { Console.WriteLine($"{name}: FAILED {x.Message}"); }
        }
    }
}
