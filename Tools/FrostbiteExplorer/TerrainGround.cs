using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Frostbite;
using Frostbite.Dxbc;
using Frostbite.Levels;
using Frostbite.Resources;

static partial class Program
{
    /// <summary>
    /// terrainground {level} [out.png x z metres] - the terrain's layers and the program that blends them, checked against the game's own shaders
    /// for each set of layers; and a picture of the ground's colour from above, that many metres across about a place.
    /// </summary>
    static void RunTerrainGround(AssetDatabase db, string level, string terrain, string path, float atX, float atZ, float across)
    {
        terrain ??= LevelReader.Read(db, level).Terrain;
        if (terrain is null || TerrainLayers.Read(db, terrain, level) is not { } layers || TerrainReader.Ground(db, terrain, level) is not { } ground) { Console.WriteLine($"{level}: no layers"); return; }
        var (program, map) = ground;
        var textures = program.Textures;
        string text = program.Function("Program", false);
        Console.WriteLine($"{level}: layers {string.Join(" ", layers.Layers.Select(l => $"{l.Index}{(l.Near is null ? "" : "+")}"))}, near looks to {string.Join(" ", layers.Layers.Where(l => l.Near is not null).Select(l => l.Reach))} m, {textures.Length} textures, {text.Length / 1024} KB of HLSL, masks {map.Masks?.Width}x{map.Masks?.Height}, colour {map.Colors?.Width}x{map.Colors?.Height}; {CheckGround(db, terrain, layers)}");
        if (path is null) return;

        const int N = 512, Mip = 256;
        var images = new ConcurrentDictionary<string, (int W, int H, float[] Rgba, bool Srgb)>();
        foreach (var name in textures)
        {
            var header = db.ReadTexture(db.Res[name]);
            images[name] = TextureDecoder.Decode(header, db.GetChunkData(header.ChunkId), Mip) is { } i ? (i.Width, i.Height, i.Rgba, header.IsSrgb) : (1, 1, new[] { 0.5f, 0.5f, 0.5f, 1 }, false);
        }
        float Texel(string name, float u, float v, int channel)
        {
            if (!images.TryGetValue(name, out var image)) return 0;
            var (w, h, rgba, srgb) = image;
            int x = (int)((u - MathF.Floor(u)) * w) % w, y = (int)((v - MathF.Floor(v)) * h) % h;
            float value = rgba[(y * w + x) * 4 + channel];
            return srgb && channel < 3 ? TextureDecoder.SrgbToLinear(value) : value;
        }
        var picture = new byte[N * N * 3];
        float step = across / N;
        Parallel.For(0, N, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, row =>
        {
            for (int column = 0; column < N; column++)
            {
                var sum = new float[3];
                var world = new Vector3(atX + (column - N / 2 + 0.5f) * step, 0, atZ + (N / 2 - row - 0.5f) * step);
                var (masks, lowest) = map.At(world.x, world.z);
                var tint = TintAt(map, world.x, world.z);
                var look = program.Run(masks, lowest, Above, (l, mask, far) => At(l, mask, far, world, tint, Texel));
                for (int c = 0; c < 3; c++) picture[(row * N + column) * 3 + c] = (byte)(255 * MathF.Pow(Math.Clamp(look[c], 0, 1), 1 / 2.2f));
            }
        });
        System.IO.File.WriteAllBytes(path, ColorPng(N, picture));
        Console.WriteLine($"wrote {path}");
    }

    // How far above the ground the picture is taken from.
    const float Above = 1000;

    static float[] At(TerrainLayers.Look look, float mask, float[] far, Vector3 world, Vector3 tint, Func<string, float, float, int, float> texel)
    {
        var e = look.Pass.Expressions;
        float Part(Vector3 v, int c) => c == 0 ? v.x : c == 1 ? v.y : v.z;
        var v = e.Evaluate((register, channel) => register switch
        {
            TerrainLayerPass.MaskRegister => mask,
            TerrainLayerPass.FarRegister => far[channel],
            TerrainLayerPass.TintRegister => Part(tint, channel),
            TerrainLayerPass.WorldRegister => Part(world, channel),
            Sm4Expressions.CameraRegister => Part(world, channel) + (channel == 1 ? Above : 0),
            _ => 0,
        }, (register, u, w, _, channel) => look.Pass.Textures.TryGetValue(register, out var name) ? texel(name, u, w, channel) : 0, Math.Max(look.Values.Max(), look.Cover));
        return look.Values.Select(x => v[x]).Prepend(look.Cover < 0 ? 1 : v[look.Cover]).ToArray();
    }

    // The colour laid over the ground, by its nearest texel.
    static Vector3 TintAt(TerrainLayerMap map, float x, float z)
    {
        var grey = new Vector3(0.5f, 0.5f, 0.5f);
        if (map.ColorSide == 0) return grey;
        float u = (x - map.ColorArea.X) / map.ColorArea.Size, v = (z - map.ColorArea.Z) / map.ColorArea.Size;
        if (u < 0 || v < 0 || u >= 1 || v >= 1) return grey;
        uint held = map.Index[map.ColorsAt + (int)(v * map.ColorSide) * map.ColorSide + (int)(u * map.ColorSide)];
        if (held < TerrainLayerMap.Paged) return grey;
        held -= TerrainLayerMap.Paged;
        int page = (int)(held / 16), inner = map.Colors.Page - 2 * map.Colors.Border;
        float scale = 1 << (int)(held % 16);
        int px = page % map.Colors.Across * map.Colors.Page + map.Colors.Border + (int)((u * scale - MathF.Floor(u * scale)) * inner);
        int py = page / map.Colors.Across * map.Colors.Page + map.Colors.Border + (int)((v * scale - MathF.Floor(v * scale)) * inner);
        int at = (py / 4 * (map.Colors.Width / 4) + px / 4) * 8;
        ushort c0 = BitConverter.ToUInt16(map.Colors.Data, at), c1 = BitConverter.ToUInt16(map.Colors.Data, at + 2);
        int pick = map.Colors.Data[at + 4 + py % 4] >> px % 4 * 2 & 3;
        static Vector3 Rgb(ushort c) => new((c >> 11 & 31) / 31f, (c >> 5 & 63) / 63f, (c & 31) / 31f);
        var (a, b) = (Rgb(c0), Rgb(c1));
        return pick switch { 0 => a, 1 => b, 2 => c0 > c1 ? a * (2 / 3f) + b * (1 / 3f) : (a + b) * 0.5f, _ => c0 > c1 ? a * (1 / 3f) + b * (2 / 3f) : default };
    }

    // The blended program against the shader the game draws each set of layers with, at random masks over noise.
    static string CheckGround(AssetDatabase db, string terrain, TerrainLayers layers)
    {
        const int Shaders = 24, Trials = 4;
        db.ResByRid.TryGetValue((ulong)db.GetPartition(terrain).Root["TerrainLayerCombinationsResource"], out var res);
        var painted = layers.Layers.Select(l => (byte)l.Index).ToArray();
        var program = TerrainProgram.Create(layers, painted, _ => false);
        var random = new Random(1);
        var report = new List<string>();
        foreach (bool near in new[] { false, true })
        {
            double sum = 0;
            int count = 0, same = 0, shaders = 0;
            foreach (var set in db.Formats.TerrainCombinations.Read(db.GetResData(res), out _).Where(c => c.Near == near && !Hides(c)).OrderBy(c => c.Shader.Length * 7919 % 101).Take(Shaders))
            {
                if (set.Masks.Any(l => !painted.Contains(l)) || db.Formats.Materials.TerrainPass(db, set.Shader, near) is not { } pass || TerrainLayerPass.Read(pass, set.Layers, set.Masks, out _) is not { } whole) continue;
                shaders++;
                // Near shaders can take no notice of the smoothness the far ones give.
                bool ownSmoothness = layers.Layers.Any(l => l.Smoothness is not null && set.Layers.Contains((byte)l.Index));
                float worst = 0;
                for (int trial = 0; trial < Trials; trial++)
                {
                    var world = new Vector3((float)random.NextDouble() * 200, 12, (float)random.NextDouble() * 200);
                    var camera = world + new Vector3(9, 12, 14);
                    var masks = painted.Select(l => set.Masks.Contains(l) ? (float)random.NextDouble() : set.Layers.Contains(l) ? 1 : 0).ToArray();
                    int lowest = Array.IndexOf(painted, set.Layers.Min());
                    var far = near ? program.RunFar(masks, lowest, (l, m, f) => TerrainLayers.Evaluate(l, m, f, world, camera)) : null;
                    var stored = near ? new[] { MathF.Sqrt(far[0]), MathF.Sqrt(far[1]), MathF.Sqrt(far[2]), far[3] * 0.5f + 0.5f, 0, far[4] * 0.5f + 0.5f, far[6], far[5] * 0.5f + 0.5f } : null;
                    var made = near ? program.Run(masks, lowest, 0, (l, m, f) => TerrainLayers.Evaluate(l, m, f, world, camera))
                        : program.RunFar(masks, lowest, (l, m, f) => TerrainLayers.Evaluate(l, m, f, world, camera));
                    var game = TerrainLayers.EvaluateWhole(whole, set.Masks.Select(l => masks[Array.IndexOf(painted, l)]).ToArray(), stored, world, camera);
                    var (a, b) = (new Vector3(made[3], made[4], made[5]).Normal, new Vector3(game[3], game[4], game[5]).Normal);
                    float error = Math.Max((a - b).Length * 0.3f, new[] { 0, 1, 2, 6 }.Where(k => k < 6 || near || !ownSmoothness).Max(k => MathF.Abs(Math.Clamp(made[k], 0, 1) - Math.Clamp(game[k], 0, 1))));
                    sum += float.IsNaN(error) ? 1 : error;
                    count++;
                    worst = Math.Max(worst, float.IsNaN(error) ? 1 : error);
                }
                if (worst < 0.03f) same++;
            }
            report.Add($"{(near ? "near" : "far")} the same as {same} of {shaders} of the game's shaders, {sum / Math.Max(count, 1):F4} off");
        }
        return string.Join(", ", report);
    }

    // Close up, a shader that draws a layer from afar only: its name gives that no other pass.
    static bool Hides(TerrainLayers.Combination set) => set.Near && System.Text.RegularExpressions.Regex.IsMatch(set.Shader, @"\dM_");

    static byte[] ColorPng(int n, byte[] rgb)
    {
        using var o = new System.IO.MemoryStream();
        using var z = new System.IO.MemoryStream();
        using (var d = new System.IO.Compression.ZLibStream(z, System.IO.Compression.CompressionLevel.Optimal, true))
            for (int y = 0; y < n; y++) { d.WriteByte(0); d.Write(rgb, y * n * 3, n * 3); }
        o.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        void Chunk(string type, byte[] data)
        {
            var length = BitConverter.GetBytes(data.Length); Array.Reverse(length); o.Write(length);
            var t = System.Text.Encoding.ASCII.GetBytes(type); o.Write(t); o.Write(data);
            var crc = BitConverter.GetBytes(Crc(t.Concat(data).ToArray())); Array.Reverse(crc); o.Write(crc);
        }
        var header = new byte[13]; var width = BitConverter.GetBytes(n); Array.Reverse(width);
        Array.Copy(width, 0, header, 0, 4); Array.Copy(width, 0, header, 4, 4); header[8] = 8; header[9] = 2;
        Chunk("IHDR", header); Chunk("IDAT", z.ToArray()); Chunk("IEND", Array.Empty<byte>());
        return o.ToArray();
    }
}
