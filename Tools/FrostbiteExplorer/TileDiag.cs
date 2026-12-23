using System;
using System.Linq;
using System.Collections.Generic;
using Frostbite;
using Frostbite.Levels;

static partial class Program
{
    /// <summary>tilediag {level} - the terrain streaming tree's chunks: where each comes from, its size and whether it's flat.</summary>
    static void RunTileDiag(AssetDatabase db, string level)
    {
        var lr = LevelReader.Read(db, level);
        var terrain = db.GetPartition(lr.Terrain).Root;
        var res = db.ResByRid[(ulong)terrain["TerrainStreamingTreeResource"]];
        var tree = db.GetResData(res);
        Console.WriteLine($"tree {tree.Length} bytes, heightscale raw {BitConverter.ToSingle(tree, 0x2F)}");
        int n = 0, flat = 0, nul = 0, patched = 0, partial = 0;
        var sizes = new System.Collections.Generic.Dictionary<int, int>();
        for (int o = 0; o + 20 <= tree.Length; o++)
        {
            uint size = BitConverter.ToUInt32(tree, o);
            if (size < 133 * 133 * 2 || size > 4_000_000) continue;
            var guid = new Guid(new ReadOnlySpan<byte>(tree, o + 4, 16));
            if (!db.Chunks.TryGetValue(guid, out var c)) continue;
            o += 19; n++;
            if (c.Data.InPatchedBundle) patched++;
            if (c.LogicalOffset != 0) partial++;
            var d = db.GetChunkData(guid);
            if (d is null) { nul++; continue; }
            sizes[d.Length] = (sizes.TryGetValue(d.Length, out var k) ? k : 0) + 1;
            var h = new ushort[133 * 133]; Buffer.BlockCopy(d, 0, h, 0, h.Length * 2);
            if (h.All(x => x == h[0])) flat++;
            if (n <= 4) Console.WriteLine($"  {guid} tree size {size} data {d.Length} logical {c.LogicalOffset}/{c.LogicalSize} {c.Data} {(c.Data.IsRaw ? ((Frostbite.FileSystem.CasFileSystemBase)db.FileSystem).FilePath(c.Data.File) : "")} first {string.Join(" ", h.Take(8))}");
        }
        Console.WriteLine($"{n} chunks, {nul} null, {flat} flat, {patched} from patched bundles, {partial} partial; data sizes {string.Join(" ", sizes.OrderByDescending(k => k.Value).Take(6).Select(k => $"{k.Key}x{k.Value}"))}");
    }
}

static partial class Program
{
    /// <summary>terrainall - every level's terrain: tile width, how many tiles are placed and the patches built.</summary>
    /// <summary>terrainall [file] - every level's terrain (or those the file lists), with a digest of its patches.</summary>
    static void RunTerrainAll(AssetDatabase db, string file = null)
    {
        foreach (var level in file != null ? System.IO.File.ReadAllLines(file).Where(l => l.Length > 0) : LevelReader.FindLevels(db))
        {
            try
            {
                var lr = LevelReader.Read(db, level);
                if (lr.Terrain is null) { Console.WriteLine($"{level}: no terrain"); continue; }
                var patches = TerrainReader.Read(db, lr.Terrain, lr.WorldSize, out var report);
                var surface = TerrainReader.SurfaceTextures(db, lr.Terrain, level); var (color, normal) = (surface.Color, surface.Normal);
                long digest = 17; foreach (var p in patches) { digest = digest * 31 + p.X.GetHashCode() ^ p.Z.GetHashCode() ^ p.Size.GetHashCode(); foreach (var h in p.Heights) digest = digest * 31 + h.GetHashCode(); }
                Console.WriteLine($"{level}: {report}; {patches.Count} patches; heights {(patches.Count > 0 ? $"{patches.Min(p => p.Heights.Min()):0.#}..{patches.Max(p => p.Heights.Max()):0.#}" : "-")}; digest {digest:X16}; ground {color} / {normal}");
            }
            catch (Exception e) { Console.WriteLine($"{level}: FAILED {e.Message}"); }
        }
    }
}
