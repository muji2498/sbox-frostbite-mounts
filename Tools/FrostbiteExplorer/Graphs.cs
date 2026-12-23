using System;
using System.IO;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>graphs {mesh...} - each section's shader graph, and its UV ranges.</summary>
    static void RunGraphs(AssetDatabase db, string[] meshes)
    {
        foreach (var mesh in meshes)
        {
            var graphs = Frostbite.Resources.GlassShaders.GraphsOf(db, mesh);
            Console.WriteLine($"== {mesh.Split('/').Last()}: {string.Join(" | ", graphs.Select(g => g?.Split('/').Last()))}");
        }
    }
}
