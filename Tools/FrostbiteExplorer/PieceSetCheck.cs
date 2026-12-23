using System;
using System.Linq;
using Frostbite;
using Frostbite.Levels;
using Frostbite.Resources;
static partial class Program
{
    /// <summary>piecesetcheck {file of level names} - skinned level meshes whose piece skeleton or clip set the level loader
    /// picked differently when a mesh with no animation of its own took the level's first animation set.</summary>
    static void RunPieceSetCheck(AssetDatabase db, string file)
    {
        static string SetStem(string set)
        {
            if (set is null) return null;
            foreach (var suffix in new[] { "_animationset", "_animset", "_anim" })
                if (set.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return set[..^suffix.Length];
            return null;
        }
        (string Skeleton, string Set) Choice(string mesh, string named)
        {
            var stem = mesh.EndsWith("_animation_mesh", StringComparison.OrdinalIgnoreCase) ? mesh[..^"_animation_mesh".Length]
                : mesh.EndsWith("_mesh", StringComparison.OrdinalIgnoreCase) ? mesh[..^"_mesh".Length] : null;
            if (stem is null) return default;
            var skel = new[] { stem, SetStem(named) }.Where(s => s is not null).Select(s => s + "_skeleton").FirstOrDefault(db.Ebx.ContainsKey);
            if (skel is null) return default;
            var set = named ?? stem + "_animationset";
            return (skel, db.Ebx.ContainsKey(set) ? set : null);
        }
        foreach (var name in System.IO.File.ReadAllLines(file).Where(l => l.Length > 0))
        {
            LevelReader level;
            try { level = LevelReader.Read(db, name); } catch (Exception e) { Console.WriteLine($"{name}: FAILED {e.Message}"); continue; }
            string first = level.Animations.Count > 0 ? level.Animations[0].Set : null;
            int changed = 0, groups = 0;
            foreach (var g in level.Meshes.GroupBy(m => m.Mesh))
            {
                int own = g.Select(m => m.Animation).FirstOrDefault(a => a >= 0 && a < level.Animations.Count && level.Animations[a].Set is not null, -1);
                string before = own >= 0 ? level.Animations[own].Set : first;
                string after = own >= 0 ? level.Animations[own].Set : null;
                if (before == after) continue;
                groups++;
                if (!db.Res.TryGetValue(g.Key, out var res) || db.ReadMeshSet(res).Type != MeshType.Skinned) continue;
                var (b, a) = (Choice(g.Key, before), Choice(g.Key, after));
                if (b == a) continue;
                changed++;
                Console.WriteLine($"  {g.Key} x{g.Count()}: before skeleton {b.Skeleton ?? "-"} clip {b.Set ?? "-"} | after skeleton {a.Skeleton ?? "-"} clip {a.Set ?? "-"}");
            }
            Console.WriteLine($"{name}: first set {first ?? "-"}; {groups} mesh groups took it without an animation of their own, {changed} skinned ones change");
        }
    }
}
