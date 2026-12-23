using System;
using Frostbite;

static partial class Program
{
    /// <summary>cubecheck {texture} - a colour cube's corner texels (x, y, z), to see which axis holds which channel.</summary>
    static void RunCubeCheck(AssetDatabase db, string name)
    {
        if (!db.Res.ContainsKey(name)) { var env = Frostbite.Levels.LevelReader.Read(db, name).Environment; Console.WriteLine($"{env.ColorGradingTexture} from {string.Join(", ", env.Sources)}"); name = env.ColorGradingTexture; }
        var header = db.ReadTexture(db.Res[name]);
        var data = db.GetChunkData(header.ChunkId);
        int n = header.Width;
        foreach (var (x, y, z) in new[] { (0, 0, 0), (n - 1, 0, 0), (0, n - 1, 0), (0, 0, n - 1), (n - 1, n - 1, n - 1), (4, 4, 4), (8, 8, 8), (16, 16, 16), (24, 24, 24) })
        {
            int o = ((z * n + y) * n + x) * 4;
            Console.WriteLine($"({x},{y},{z}): bytes {data[o]} {data[o + 1]} {data[o + 2]} {data[o + 3]}");
        }
    }
}
