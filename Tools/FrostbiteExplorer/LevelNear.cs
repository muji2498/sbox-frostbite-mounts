using System;
using System.Linq;
using Frostbite;

static partial class Program
{
    /// <summary>levelnear {level} {minY} {maxY} [pattern] - mesh instances placed between two heights, by mesh; with a pattern, each instance's switches.</summary>
    static void RunLevelNear(AssetDatabase db, string level, float minY, float maxY, string pattern)
    {
        var lr = Frostbite.Levels.LevelReader.Read(db, level);
        foreach (var g in lr.Meshes.Where(m => m.Transform.M42 >= minY && m.Transform.M42 <= maxY && (pattern == null || m.Mesh.Contains(pattern, StringComparison.OrdinalIgnoreCase))).GroupBy(m => m.Mesh).OrderBy(g => g.Key))
        {
            Console.WriteLine($"{g.Count(),4} {g.Key}  e.g. {g.First().Transform.Translation}");
            if (pattern != null)
                foreach (var m in g)
                    Console.WriteLine($"       at {m.Transform.Translation} mover {m.Mover} explosive {m.Explosive} enabled {m.Enabled} visible {m.Visible} breakable {m.Breakable} anim {m.Animation} det {((System.Numerics.Matrix4x4)m.Transform).GetDeterminant():F3} rows {m.Transform.M11:F2},{m.Transform.M12:F2},{m.Transform.M13:F2} / {m.Transform.M21:F2},{m.Transform.M22:F2},{m.Transform.M23:F2} / {m.Transform.M31:F2},{m.Transform.M32:F2},{m.Transform.M33:F2}");
        }
    }
}

static partial class Program
{
    /// <summary>levelbox {level} {x0} {x1} {z0} {z1} - mesh instances placed inside a box on the ground plane (Frostbite metres).</summary>
    static void RunLevelBox(AssetDatabase db, string level, float x0, float x1, float z0, float z1)
    {
        var lr = Frostbite.Levels.LevelReader.Read(db, level);
        foreach (var m in lr.Meshes.Where(m => m.Transform.M41 >= x0 && m.Transform.M41 <= x1 && m.Transform.M43 >= z0 && m.Transform.M43 <= z1).OrderBy(m => m.Mesh))
            Console.WriteLine($"{m.Mesh} at {m.Transform.Translation} en {m.Enabled} vis {m.Visible} brk {m.Breakable} anim {m.Animation} mover {m.Mover}");
    }
}
