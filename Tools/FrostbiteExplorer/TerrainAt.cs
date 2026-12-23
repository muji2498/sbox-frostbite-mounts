using System.Collections.Generic;
using System;
using System.Linq;
using Frostbite;

static partial class Program
{
    /// <summary>terrainat {level} {x,z}... - the terrain height the current reader gives at points (Frostbite metres), from the finest patch there.</summary>
    static void RunTerrainAt(AssetDatabase db, string level, string[] points)
    {
        var lr = Frostbite.Levels.LevelReader.Read(db, level);
        var patches = Frostbite.Levels.TerrainReader.Read(db, lr.Terrain, lr.WorldSize);
        Console.WriteLine($"{lr.Terrain}: {patches.Count} patches, offset {lr.TerrainTransform.Translation}");
        foreach (var p in points)
        {
            var xz = p.Split(',').Select(float.Parse).ToArray();
            var patch = patches.Where(t => xz[0] >= t.X && xz[0] <= t.X + t.Size && xz[1] >= t.Z && xz[1] <= t.Z + t.Size).OrderBy(t => t.Size).FirstOrDefault();
            if (patch == null) { Console.WriteLine($"{p}: no patch"); continue; }
            int n = patch.Samples; float step = patch.Size / (n - 1);
            int i = (int)MathF.Round((xz[0] - patch.X) / step), j = (int)MathF.Round((xz[1] - patch.Z) / step);
            Console.WriteLine($"{p}: {patch.Heights[j * n + i]:0.00} m (patch {patch.Size} m, depth {patch.Depth})");
        }
    }
}

static partial class Program
{
    /// <summary>terraindepths {level} - the terrain reader's report, and its patches by size.</summary>
    static void RunTerrainDepths(AssetDatabase db, string level)
    {
        var lr = Frostbite.Levels.LevelReader.Read(db, level);
        var patches = Frostbite.Levels.TerrainReader.Read(db, lr.Terrain, lr.WorldSize, out var report);
        Console.WriteLine(report);
        foreach (var g in patches.GroupBy(p => p.Size).OrderBy(g => g.Key))
            Console.WriteLine($"{g.Key,6} m: {g.Count()} patches, x {g.Min(p => p.X):0}..{g.Max(p => p.X + p.Size):0}, z {g.Min(p => p.Z):0}..{g.Max(p => p.Z + p.Size):0}, samples {g.First().Samples}");
    }
}

static partial class Program
{
    /// <summary>terrainfit {level} - per terrain patch, how far the trees standing in it are above our terrain (median, count).</summary>
    static void RunTerrainFit(AssetDatabase db, string level)
    {
        var lr = Frostbite.Levels.LevelReader.Read(db, level);
        var patches = Frostbite.Levels.TerrainReader.Read(db, lr.Terrain, lr.WorldSize);
        var trees = lr.Meshes.Where(m => m.Mesh.Contains("vegetation/") && !m.Mesh.Contains("ivy") && !m.Mesh.Contains("hanging")).Select(m => m.Transform.Translation).ToList();
        var rows = new List<(Frostbite.Levels.TerrainPatch P, float Err)>();
        foreach (var t in trees)
        {
            var p = patches.Where(p => t.x >= p.X && t.x < p.X + p.Size && t.z >= p.Z && t.z < p.Z + p.Size).OrderBy(p => p.Size).FirstOrDefault();
            if (p == null) continue;
            float s = p.Size / (p.Samples - 1); int i = (int)MathF.Round((t.x - p.X) / s), j = (int)MathF.Round((t.z - p.Z) / s);
            rows.Add((p, t.y - p.Heights[j * p.Samples + i]));
        }
        Console.WriteLine($"{rows.Count} trees; within 1 m {rows.Count(r => MathF.Abs(r.Err) < 1) * 100 / rows.Count}%");
        foreach (var g in rows.GroupBy(r => r.P).Select(g => (P: g.Key, Med: g.Select(r => r.Err).OrderBy(e => e).ElementAt(g.Count() / 2), N: g.Count(), Ok: g.Count(r => MathF.Abs(r.Err) < 1)))
            .Where(g => MathF.Abs(g.Med) > 2).OrderBy(g => g.P.Z).ThenBy(g => g.P.X))
            Console.WriteLine($"  patch {g.P.Size} m at x {g.P.X:0} z {g.P.Z:0} (depth {g.P.Depth}): {g.N} trees, median tree - terrain {g.Med:0.0} m, {g.Ok} within 1 m");
    }
}

static partial class Program
{
    /// <summary>terrainrefs {level} - the terrain tree's (size, chunk) records: found in the index or not, by size.</summary>
    static void RunTerrainRefs(AssetDatabase db, string level)
    {
        var lr = Frostbite.Levels.LevelReader.Read(db, level);
        var terrain = db.GetPartition(lr.Terrain).Root;
        var res = db.ResByRid[(ulong)terrain["TerrainStreamingTreeResource"]];
        var tree = db.GetResData(res);
        Console.WriteLine($"tree {tree.Length} bytes");
        int found = 0, missing = 0; var sizes = new Dictionary<uint, (int F, int M)>();
        for (int o = 0; o + 20 <= tree.Length; o++)
        {
            uint size = BitConverter.ToUInt32(tree, o);
            if (size < 69 * 69 * 2 || size > 4_000_000) continue;
            var guid = new Guid(new ReadOnlySpan<byte>(tree, o + 4, 16));
            // a guid record: version nibble 4 or a chunk-ish layout; count only plausible ones
            bool known = db.Chunks.ContainsKey(guid);
            var s = sizes.GetValueOrDefault(size);
            if (known) { found++; sizes[size] = (s.F + 1, s.M); o += 19; }
            else if (o % 4 == 0 && (tree[o + 4 + 7] >> 4) is >= 1 and <= 5 && tree[o + 4 + 8] >= 0x80) { missing++; sizes[size] = (s.F, s.M + 1); }
        }
        Console.WriteLine($"found {found}, plausible missing {missing}");
        foreach (var (k, v) in sizes.Where(kv => kv.Value.F + kv.Value.M > 1).OrderByDescending(kv => kv.Value.F + kv.Value.M).Take(15)) Console.WriteLine($"  size {k}: found {v.F} missing {v.M}");
    }
}

static partial class Program
{
    /// <summary>terrainshift {level} - trees within 1.5 m of the terrain with its patches shifted by whole 128 m steps (and mirrored), best first.</summary>
    static void RunTerrainShift(AssetDatabase db, string level)
    {
        var lr = Frostbite.Levels.LevelReader.Read(db, level);
        var patches = Frostbite.Levels.TerrainReader.Read(db, lr.Terrain, lr.WorldSize);
        var trees = lr.Meshes.Where(m => m.Mesh.Contains("vegetation/")).Select(m => m.Transform.Translation).ToList();
        float H(float x, float z)
        {
            var p = patches.Where(p => x >= p.X && x < p.X + p.Size && z >= p.Z && z < p.Z + p.Size).OrderBy(p => p.Size).FirstOrDefault();
            if (p == null) return float.NaN;
            float s = p.Size / (p.Samples - 1); int i = Math.Clamp((int)MathF.Round((x - p.X) / s), 0, p.Samples - 1), j = Math.Clamp((int)MathF.Round((z - p.Z) / s), 0, p.Samples - 1);
            return p.Heights[j * p.Samples + i];
        }
        var results = new List<(int Hits, string What)>();
        foreach (var k in new[] { 0.5f, 1f, 2f })
        foreach (var mx in new[] { 1, -1 }) foreach (var mz in new[] { 1, -1 }) foreach (var swap in new[] { false, true })
            for (int dx = -24; dx <= 24; dx++) for (int dz = -24; dz <= 24; dz++)
            {
                int hits = 0;
                foreach (var t in trees)
                {
                    float x = t.x * mx * k, z = t.z * mz * k; if (swap) (x, z) = (z, x);
                    float h = H(x - dx * 64, z - dz * 64);
                    if (MathF.Abs(h - t.y) < 1.5f) hits++;
                }
                results.Add((hits, $"scale {k} mirror x{mx} z{mz} swap {swap} shift {dx * 64},{dz * 64}"));
            }
        Console.WriteLine($"{trees.Count} trees");
        foreach (var r in results.OrderByDescending(r => r.Hits).Take(12)) Console.WriteLine($"  {r.Hits,4} {r.What}");
    }
}

static partial class Program
{
    /// <summary>terrainheader {level...} - the streaming tree's first bytes as floats at every byte offset that reads as a sane float.</summary>
    static void RunTerrainHeader(AssetDatabase db, string[] levels)
    {
        foreach (var level in levels)
        {
            var lr = Frostbite.Levels.LevelReader.Read(db, level);
            var tree = db.GetResData(db.ResByRid[(ulong)db.GetPartition(lr.Terrain).Root["TerrainStreamingTreeResource"]]);
            Console.WriteLine($"{level}: {tree.Length} bytes; hex {BitConverter.ToString(tree, 0, 0x80)}");
            for (int o = 0; o < 0x60; o++) { float f = BitConverter.ToSingle(tree, o); if (MathF.Abs(f) > 0.01f && MathF.Abs(f) < 100000 && f == MathF.Round(f * 1000) / 1000) Console.Write($" @{o:X2}={f}"); }
            Console.WriteLine();
        }
    }
}

static partial class Program
{
    /// <summary>terrainswap {level} - for each patch the trees disagree with, the patches of its size whose heights fit those trees if moved there.</summary>
    static void RunTerrainSwap(AssetDatabase db, string level)
    {
        var lr = Frostbite.Levels.LevelReader.Read(db, level);
        var patches = Frostbite.Levels.TerrainReader.Read(db, lr.Terrain, lr.WorldSize);
        var trees = lr.Meshes.Where(m => m.Mesh.Contains("vegetation/")).Select(m => m.Transform.Translation).ToList();
        Frostbite.Levels.TerrainPatch At(float x, float z) => patches.Where(p => x >= p.X && x < p.X + p.Size && z >= p.Z && z < p.Z + p.Size).OrderBy(p => p.Size).FirstOrDefault();
        float Sample(Frostbite.Levels.TerrainPatch p, float u, float v, int rot)
        {
            // u, v in 0..1 within the patch, turned by rot quarter turns
            for (int r = 0; r < rot; r++) (u, v) = (v, 1 - u);
            int n = p.Samples; int i = Math.Clamp((int)MathF.Round(u * (n - 1)), 0, n - 1), j = Math.Clamp((int)MathF.Round(v * (n - 1)), 0, n - 1);
            return p.Heights[j * n + i];
        }
        foreach (var g in trees.GroupBy(t => At(t.x, t.z)).Where(g => g.Key != null && g.Count() >= 5).OrderBy(g => g.Key.Z).ThenBy(g => g.Key.X))
        {
            var home = g.Key;
            int Hits(Frostbite.Levels.TerrainPatch p, int rot, float dy) => g.Count(t => MathF.Abs(Sample(p, (t.x - home.X) / home.Size, (t.z - home.Z) / home.Size, rot) + dy - t.y) < 1.5f);
            int own = Hits(home, 0, 0);
            var best = patches.Where(p => p.Size == home.Size).SelectMany(p => Enumerable.Range(0, 4).Select(r => (P: p, R: r, H: Hits(p, r, 0)))).OrderByDescending(b => b.H).Take(3).ToList();
            Console.WriteLine($"patch x {home.X:0} z {home.Z:0} ({home.Size} m): {g.Count()} trees, own fit {own}; best: " + string.Join("; ", best.Select(b => $"x {b.P.X:0} z {b.P.Z:0} rot {b.R} fits {b.H}")));
        }
    }
}

static partial class Program
{
    /// <summary>terrainmap {level} {out.png} {half} - the terrain heights over [-half, half] metres, with the water-landscaping meshes marked white.</summary>
    static void RunTerrainMap(AssetDatabase db, string level, string path, float half)
    {
        var lr = Frostbite.Levels.LevelReader.Read(db, level);
        var patches = Frostbite.Levels.TerrainReader.Read(db, lr.Terrain, lr.WorldSize);
        int N = 768; var img = new byte[N * N];
        float lo = 20, hi = 80;
        foreach (var p in patches)
        {
            int n = p.Samples; float s = p.Size / (n - 1);
            for (int j = 0; j < n; j++) for (int i = 0; i < n; i++)
            {
                float x = p.X + i * s, z = p.Z + j * s;
                int px = (int)((x + half) / (2 * half) * N), py = N - 1 - (int)((z + half) / (2 * half) * N);
                if (px < 0 || py < 0 || px >= N || py >= N) continue;
                float h = p.Heights[j * n + i];
                byte v = (byte)Math.Clamp(10 + 190 * (h - lo) / (hi - lo), 0, 200);
                if (img[py * N + px] == 0 || p.Size <= 128) img[py * N + px] = v;
            }
        }
        foreach (var m in lr.Meshes.Where(m => m.Mesh.Contains("waterlandscaping") || m.Mesh.Contains("curb") || m.Mesh.Contains("kerb")))
        {
            var t = m.Transform.Translation;
            int px = (int)((t.x + half) / (2 * half) * N), py = N - 1 - (int)((t.z + half) / (2 * half) * N);
            for (int a = -1; a <= 1; a++) for (int b = -1; b <= 1; b++) if (px + a >= 0 && py + b >= 0 && px + a < N && py + b < N) img[(py + b) * N + px + a] = 255;
        }
        System.IO.File.WriteAllBytes(path, Png(N, img));
    }

    static byte[] Png(int n, byte[] gray)
    {
        using var raw = new System.IO.MemoryStream();
        for (int y = 0; y < n; y++) { raw.WriteByte(0); raw.Write(gray, y * n, n); }
        using var z = new System.IO.MemoryStream();
        using (var d = new System.IO.Compression.ZLibStream(z, System.IO.Compression.CompressionLevel.Optimal, true)) { raw.Position = 0; raw.CopyTo(d); }
        using var o = new System.IO.MemoryStream();
        o.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        void Chunk(string type, byte[] data)
        {
            var len = BitConverter.GetBytes(data.Length); Array.Reverse(len); o.Write(len);
            var t = System.Text.Encoding.ASCII.GetBytes(type); o.Write(t); o.Write(data);
            var crc = BitConverter.GetBytes(Crc(t.Concat(data).ToArray())); Array.Reverse(crc); o.Write(crc);
        }
        var hdr = new byte[13]; var w = BitConverter.GetBytes(n); Array.Reverse(w);
        Array.Copy(w, 0, hdr, 0, 4); Array.Copy(w, 0, hdr, 4, 4); hdr[8] = 8; hdr[9] = 0;
        Chunk("IHDR", hdr); Chunk("IDAT", z.ToArray()); Chunk("IEND", Array.Empty<byte>());
        return o.ToArray();
    }
}

static partial class Program
{
    /// <summary>terrainscale {level} - trees within 1 m of the terrain read at (k x, k z), for a few k about the centre.</summary>
    static void RunTerrainScale(AssetDatabase db, string level)
    {
        var lr = Frostbite.Levels.LevelReader.Read(db, level);
        var patches = Frostbite.Levels.TerrainReader.Read(db, lr.Terrain, lr.WorldSize);
        var trees = lr.Meshes.Where(m => m.Mesh.Contains("vegetation/")).Select(m => m.Transform.Translation).ToList();
        float H(float x, float z)
        {
            var p = patches.Where(p => x >= p.X && x < p.X + p.Size && z >= p.Z && z < p.Z + p.Size).OrderBy(p => p.Size).FirstOrDefault();
            if (p == null) return float.NaN;
            float s = p.Size / (p.Samples - 1); int i = Math.Clamp((int)MathF.Round((x - p.X) / s), 0, p.Samples - 1), j = Math.Clamp((int)MathF.Round((z - p.Z) / s), 0, p.Samples - 1);
            return p.Heights[j * p.Samples + i];
        }
        var rows = new List<(int Pct, string What)>();
        foreach (var k in new[] { 0.25f, 0.5f, 1f, 2f, 4f })
            for (int dx = -8; dx <= 8; dx++) for (int dz = -8; dz <= 8; dz++)
            {
                if (k != 2 && (dx != 0 || dz != 0)) continue;
                var errs = trees.Select(t => MathF.Abs(H(t.x * k + dx * 64, t.z * k + dz * 64) - t.y)).Where(e => !float.IsNaN(e)).OrderBy(e => e).ToList();
                rows.Add((errs.Count(e => e < 1) * 100 / Math.Max(1, errs.Count), $"k {k} offset {dx * 64},{dz * 64}: median {errs[errs.Count / 2]:0.00} m"));
            }
        foreach (var r in rows.OrderByDescending(r => r.Pct).Take(8)) Console.WriteLine($"{r.Pct,3}% {r.What}");
    }
}

static partial class Program
{
    /// <summary>terraintopsize - for every level with terrain: the top tile size the reader derives from the world size, and 32 &lt;&lt; the tree's byte 0x28.</summary>
    static void RunTerrainTopSize(AssetDatabase db)
    {
        foreach (var level in db.Ebx.Keys.Where(k => k.Contains("/levels/") || k.StartsWith("levels/")).Where(k => { var parts = k.Split('/'); return parts.Length >= 2 && parts[^1] == parts[^2] && !k.Contains("frontend"); }).OrderBy(k => k))
        {
            try
            {
                var lr = Frostbite.Levels.LevelReader.Read(db, level);
                if (lr.Terrain == null) continue;
                var tree = db.GetResData(db.ResByRid[(ulong)db.GetPartition(lr.Terrain).Root["TerrainStreamingTreeResource"]]);
                Frostbite.Levels.TerrainReader.Read(db, lr.Terrain, lr.WorldSize, out var report);
                var patches = Frostbite.Levels.TerrainReader.Read(db, lr.Terrain, lr.WorldSize);
                var trees = lr.Meshes.Where(m => m.Mesh.Contains("vegetation/")).Select(m => m.Transform.Translation).ToList();
                float H(float x, float z)
                {
                    var p = patches.Where(p => x >= p.X && x < p.X + p.Size && z >= p.Z && z < p.Z + p.Size).OrderBy(p => p.Size).FirstOrDefault();
                    if (p == null) return float.NaN;
                    float s = p.Size / (p.Samples - 1); int i = Math.Clamp((int)MathF.Round((x - p.X) / s), 0, p.Samples - 1), j = Math.Clamp((int)MathF.Round((z - p.Z) / s), 0, p.Samples - 1);
                    return p.Heights[j * p.Samples + i];
                }
                string Fit(float k) { var e = trees.Select(t => MathF.Abs(H(t.x * k, t.z * k) - t.y)).Where(v => !float.IsNaN(v)).ToList(); return e.Count == 0 ? "-" : $"{e.Count(v => v < 1) * 100 / e.Count}%"; }
                float minX = BitConverter.ToSingle(tree, 0x6C), minZ = BitConverter.ToSingle(tree, 0x74), maxX = BitConverter.ToSingle(tree, 0x78), maxZ = BitConverter.ToSingle(tree, 0x80);
                float span = (maxX - minX) / tree[0x11], k = lr.WorldSize / span;
                Console.WriteLine($"RULE {level}: box x {minX}..{maxX} z {minZ}..{maxZ}, b11 {tree[0x11]}, span {span} vs world {lr.WorldSize} -> k {k}; fit k1 {Fit(1)}, rule {Fit(k)}");
                Console.WriteLine($"{level}: world {lr.WorldSize}, byte28 {tree[0x28]} -> {32 << tree[0x28]} m, depth {tree[0x24]}; reader: {report[(report.IndexOf("top level") is var i && i >= 0 ? i : 0)..]}");
            }
            catch (Exception e) { Console.WriteLine($"{level}: {e.Message}"); }
        }
    }
}
