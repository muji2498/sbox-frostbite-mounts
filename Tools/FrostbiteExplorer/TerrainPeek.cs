using System.Collections.Generic;
using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    /// <summary>terrainres {prefix} - res under a folder: type, size, meta, first bytes.</summary>
    static void RunTerrainRes(AssetDatabase db, string prefix)
    {
        foreach (var r in db.Res.Values.Where(r => r.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).OrderBy(r => r.Name))
        {
            byte[] d; try { d = db.GetResData(r); } catch (Exception e) { Console.WriteLine($"{r.Name} {e.Message}"); continue; }
            Console.WriteLine($"{r.Name} type {r.ResType:X8} rid {r.ResRid:X16} size {d.Length} meta {BitConverter.ToString(r.ResMeta ?? Array.Empty<byte>())}");
            for (int k = 0; k < Math.Min(8, d.Length / 16); k++) Console.WriteLine($"    {k*16:X4}: " + string.Join(" ", Enumerable.Range(0, 4).Select(j => BitConverter.ToUInt32(d, k * 16 + j * 4).ToString("X8"))));
        }
    }
}
static partial class Program
{
    /// <summary>chunkrefs {res} - chunk guids found inside a resource, with offsets and chunk sizes.</summary>
    static void RunChunkRefs(AssetDatabase db, string name)
    {
        var d = db.GetResData(db.Res[name]);
        int n = 0; var offs = new System.Collections.Generic.List<int>();
        for (int o = 0; o + 16 <= d.Length; o++)
        {
            var g = new Guid(new ReadOnlySpan<byte>(d, o, 16));
            if (db.Chunks.TryGetValue(g, out var c)) { if (n < 12) Console.WriteLine($"  @{o:X6} {g} logical {c.LogicalOffset} size {c.LogicalSize}"); offs.Add(o); n++; }
        }
        Console.WriteLine($"{n} chunk refs; strides: " + string.Join(" ", offs.Zip(offs.Skip(1), (a, b) => b - a).GroupBy(x => x).OrderByDescending(g => g.Count()).Take(5).Select(g => $"{g.Key}x{g.Count()}")));
        if (offs.Count > 0) { int o0 = offs[0]; Console.WriteLine("around first: " + string.Join(" ", Enumerable.Range(-8, 20).Select(k => BitConverter.ToUInt32(d, o0 + k * 4).ToString("X8")))); }
    }
}
static partial class Program
{
    /// <summary>terrainchunks {res} - every chunk the resource references: real size, first bytes.</summary>
    static void RunTerrainChunks(AssetDatabase db, string name)
    {
        var d = db.GetResData(db.Res[name]);
        for (int o = 0; o + 16 <= d.Length; o++)
        {
            var g = new Guid(new ReadOnlySpan<byte>(d, o, 16));
            if (!db.Chunks.ContainsKey(g)) continue;
            var c = db.GetChunkData(g);
            uint pre = BitConverter.ToUInt32(d, o - 4);
            Console.WriteLine($"@{o:X6} pre {pre,8} len {c?.Length,8} after {BitConverter.ToString(d, o + 16, 8)} | " + (c == null ? "" : string.Join(" ", Enumerable.Range(0, Math.Min(8, c.Length / 4)).Select(k => BitConverter.ToUInt32(c, k * 4).ToString("X8")))));
        }
    }
}
static partial class Program
{
    static void RunResHex(AssetDatabase db, string name, int from, int len)
    {
        var d = db.GetResData(db.Res[name]);
        for (int o = from; o < Math.Min(d.Length, from + len); o += 32) Console.WriteLine($"{o:X6}: " + BitConverter.ToString(d, o, Math.Min(32, d.Length - o)).Replace("-", " "));
    }
}
static partial class Program
{
    /// <summary>rowwidth {res} {offset hex} - for a referenced chunk, the u16 stride that best matches neighbouring rows.</summary>
    static void RunRowWidth(AssetDatabase db, string name, int at)
    {
        var d = db.GetResData(db.Res[name]);
        var c = db.GetChunkData(new Guid(new ReadOnlySpan<byte>(d, at, 16)));
        int n = c.Length / 2; var h = new int[n]; for (int i = 0; i < n; i++) h[i] = BitConverter.ToUInt16(c, i * 2);
        Console.WriteLine($"len {c.Length} u16 {n}; sqrt {Math.Sqrt(n):F2}");
        var best = Enumerable.Range(16, 400).Select(w => (w, e: Enumerable.Range(0, Math.Min(n - w, 20000)).Average(i => (double)Math.Abs(h[i] - h[i + w])))).OrderBy(x => x.e).Take(6);
        foreach (var b in best) Console.WriteLine($"  width {b.w} err {b.e:F2}");
        Console.WriteLine($"  width 1 err {Enumerable.Range(0, 20000).Average(i => (double)Math.Abs(h[i] - h[i + 1])):F2}");
        Console.WriteLine("tail: " + BitConverter.ToString(c, c.Length - 48));
    }
}
static partial class Program
{
    /// <summary>tile133 {res} {offset hex} {byte start} - smoothness of a 133x133 u16 grid at a chunk position.</summary>
    static void RunTile133(AssetDatabase db, string name, int at, int start)
    {
        var d = db.GetResData(db.Res[name]);
        var c = db.GetChunkData(new Guid(new ReadOnlySpan<byte>(d, at, 16)));
        int W = 133;
        int H(int i) => BitConverter.ToUInt16(c, start + i * 2);
        double ex = 0, ey = 0; int n = 0;
        for (int y = 0; y < W - 1; y++) for (int x = 0; x < W - 1; x++) { ex += Math.Abs(H(y * W + x) - H(y * W + x + 1)); ey += Math.Abs(H(y * W + x) - H((y + 1) * W + x)); n++; }
        Console.WriteLine($"len {c.Length} start {start}: dx {ex / n:F2} dy {ey / n:F2}  range {Enumerable.Range(0, W * W).Min(H)}..{Enumerable.Range(0, W * W).Max(H)}");
        for (int y = 0; y < 133; y += 22) Console.WriteLine("   " + string.Join(" ", Enumerable.Range(0, 12).Select(x => H(y * W + x * 11).ToString("X4"))));
    }
}
static partial class Program
{
    /// <summary>treetokens {res} {from hex} - the bytes as a token stream, (size, chunk guid) records as [C size].</summary>
    static void RunTreeTokens(AssetDatabase db, string name, int from)
    {
        var d = db.GetResData(db.Res[name]);
        var sb = new System.Text.StringBuilder();
        int idx = 0;
        for (int o = from; o < d.Length;)
        {
            if (o + 20 <= d.Length && db.Chunks.TryGetValue(new Guid(new ReadOnlySpan<byte>(d, o + 4, 16)), out _))
            { sb.Append($"\n#{idx++} @{o:X5} [C {BitConverter.ToUInt32(d, o)}] "); o += 20; continue; }
            sb.Append(d[o].ToString("X2")).Append(' '); o++;
        }
        Console.WriteLine(sb.ToString());
    }
}
static partial class Program
{
    /// <summary>treenodes {res} - node bounding boxes (minX minY minZ maxX maxY maxZ, square in XZ) in file order.</summary>
    static void RunTreeNodes(AssetDatabase db, string name)
    {
        var d = db.GetResData(db.Res[name]);
        float F(int o) => BitConverter.ToSingle(d, o);
        int n = 0, prev = 0; var sizes = new System.Collections.Generic.Dictionary<float, int>();
        for (int o = 0; o + 24 <= d.Length; o++)
        {
            float x0 = F(o), z0 = F(o + 8), x1 = F(o + 12), z1 = F(o + 20);
            float s = x1 - x0;
            if (!(s >= 16 && s <= 8192) || Math.Abs((z1 - z0) - s) > 1e-3 || x0 < -4096 || x1 > 4096 || z0 < -4096 || z1 > 4096) continue;
            if (Math.Abs(x0 / s - Math.Round(x0 / s)) > 1e-4 || Math.Abs(z0 / s - Math.Round(z0 / s)) > 1e-4) continue;
            float y0 = F(o + 4), y1 = F(o + 16);
            if (!(y1 >= y0) || Math.Abs(y0) > 5000 || Math.Abs(y1) > 5000) continue;
            sizes[s] = sizes.GetValueOrDefault(s) + 1;
            if (Environment.GetEnvironmentVariable("ALLNODES") != null || n < 40) Console.WriteLine($"@{o:X5} (+{o - prev,4}) size {s,5} x {x0,6} z {z0,6} y {y0:F1}..{y1:F1}  pre {d[o - 1]:X2} post {BitConverter.ToString(d, o + 24, 6)}");
            prev = o; n++;
        }
        Console.WriteLine($"{n} nodes; by size: " + string.Join(" ", sizes.OrderByDescending(k => k.Key).Select(k => $"{k.Key}:{k.Value}")));
    }
}
static partial class Program
{
    record TNode(int Offset, float Size, float X, float Z);

    static List<TNode> TreeNodeList(byte[] d)
    {
        float F(int o) => BitConverter.ToSingle(d, o);
        var list = new List<TNode>();
        for (int o = 0; o + 24 <= d.Length && o < 0x19F0; o++)
        {
            float x0 = F(o), z0 = F(o + 8), x1 = F(o + 12), z1 = F(o + 20), s = x1 - x0;
            if (!(s >= 16 && s <= 8192) || Math.Abs((z1 - z0) - s) > 1e-3 || x0 < -4096 || x1 > 4096 || z0 < -4096 || z1 > 4096) continue;
            if (Math.Abs(x0 / s - Math.Round(x0 / s)) > 1e-4 || Math.Abs(z0 / s - Math.Round(z0 / s)) > 1e-4) continue;
            float y0 = F(o + 4), y1 = F(o + 16);
            if (!(y1 >= y0) || Math.Abs(y0) > 5000 || Math.Abs(y1) > 5000) continue;
            list.Add(new TNode(o, s, x0, z0));
        }
        return list;
    }

    /// <summary>tablegrammar {res} - which per-node flag grammar consumes the payload table exactly.</summary>
    static void RunTableGrammar(AssetDatabase db, string name)
    {
        var d = db.GetResData(db.Res[name]);
        var nodes = TreeNodeList(d);
        bool HasKids(int i) => i + 1 < nodes.Count && nodes[i + 1].Size < nodes[i].Size;
        int firstC = -1, records = 0;
        bool IsC(int o) => o + 20 <= d.Length && db.Chunks.ContainsKey(new Guid(new ReadOnlySpan<byte>(d, o + 4, 16)));
        for (int o = 0x12000; o < d.Length; o++) if (IsC(o)) { if (firstC < 0) firstC = o; records++; o += 19; }
        Console.WriteLine($"{nodes.Count} nodes, {records} records, first at {firstC:X}");
        var grammars = new (string Name, Func<int, int, (int pos, int cs)?> Parse)[]
        {
            ("G1 flag[C]", (start, _) => { int o = start, cs = 0; for (int i = 0; i <= nodes.Count; i++) { if (o >= d.Length) return null; byte f = d[o++]; if (f > 1) return null; if (f == 1) { if (!IsC(o)) return null; o += 20; cs++; } } return (o, cs); }),
            ("G2 flag[C] flag[C]", (start, _) => { int o = start, cs = 0; for (int i = 0; i <= nodes.Count; i++) for (int k = 0; k < 2; k++) { if (o >= d.Length) return null; byte f = d[o++]; if (f > 1) return null; if (f == 1) { if (!IsC(o)) return null; o += 20; cs++; } } return (o, cs); }),
            ("G3 flag[C] kids?flag[C]", (start, _) => { int o = start, cs = 0; for (int i = 0; i < nodes.Count; i++) { int k2 = HasKids(i) ? 2 : 1; for (int k = 0; k < k2; k++) { if (o >= d.Length) return null; byte f = d[o++]; if (f > 1) return null; if (f == 1) { if (!IsC(o)) return null; o += 20; cs++; } } } return (o, cs); }),
            ("G4 flag[C] flag[C] flag[C]", (start, _) => { int o = start, cs = 0; for (int i = 0; i <= nodes.Count; i++) for (int k = 0; k < 3; k++) { if (o >= d.Length) return null; byte f = d[o++]; if (f > 1) return null; if (f == 1) { if (!IsC(o)) return null; o += 20; cs++; } } return (o, cs); }),
        };
        foreach (var g in grammars)
            for (int start = firstC - 2000; start <= firstC; start++)
            {
                var r = g.Parse(start, 0);
                if (r is { } ok && ok.cs == records) Console.WriteLine($"{g.Name}: start {start:X} ends {ok.pos:X} of {d.Length:X}");
            }
    }
}
static partial class Program
{
    /// <summary>packborders {res} {offset hex} - in a 4-tile pack, which columns/rows of one tile repeat in another.</summary>
    static void RunPackBorders(AssetDatabase db, string name, int at)
    {
        var d = db.GetResData(db.Res[name]);
        var c = db.GetChunkData(new Guid(new ReadOnlySpan<byte>(d, at, 16)));
        const int W = 133, T = 37759;
        int H(int t, int x, int y) => BitConverter.ToUInt16(c, t * T + (y * W + x) * 2);
        for (int a = 0; a < 4; a++) for (int b = 0; b < 4; b++) if (a != b)
        {
            // a's column ca == b's column cb (all rows)?  a's row ra == b's row rb?
            for (int ca = 120; ca < W; ca++) for (int cb = 0; cb < 13; cb++)
                if (Enumerable.Range(0, W).All(y => H(a, ca, y) == H(b, cb, y)) && Enumerable.Range(0, W).Any(y => H(a, ca, y) != H(a, ca, 0)))
                    Console.WriteLine($"tile {a} col {ca} == tile {b} col {cb}");
            for (int ra = 120; ra < W; ra++) for (int rb = 0; rb < 13; rb++)
                if (Enumerable.Range(0, W).All(x => H(a, x, ra) == H(b, x, rb)) && Enumerable.Range(0, W).Any(x => H(a, x, ra) != H(a, 0, ra)))
                    Console.WriteLine($"tile {a} row {ra} == tile {b} row {rb}");
        }
        Console.WriteLine($"len {c.Length}; tail bytes per tile: " + BitConverter.ToString(c, 35378, 24));
    }
}
static partial class Program
{
    /// <summary>terrainsolve {res} - place each height tile at the quadtree node it matches best.</summary>
    static void RunTerrainSolve(AssetDatabase db, string name)
    {
        var d = db.GetResData(db.Res[name]);
        const int W = 133, T = 37759, M = 4356;
        var nodes = TreeNodeList(d);
        nodes.Insert(0, new TNode(0, 8192, -4096, -4096));
        bool IsC(int o) => o + 20 <= d.Length && db.Chunks.ContainsKey(new Guid(new ReadOnlySpan<byte>(d, o + 4, 16)));
        var tiles = new List<(int rec, int sub, ushort[] h)>();
        int rec = 0;
        for (int o = 0x12000; o < d.Length; o++)
        {
            if (!IsC(o)) continue;
            uint size = BitConverter.ToUInt32(d, o);
            var c = db.GetChunkData(new Guid(new ReadOnlySpan<byte>(d, o + 4, 16)));
            int count = size == 4 * T ? 4 : (size >= T && (size - T) % M == 0 ? 1 : 0);
            if (c != null) for (int k = 0; k < count; k++) { var h = new ushort[W * W]; Buffer.BlockCopy(c, k * T, h, 0, W * W * 2); tiles.Add((rec, k, h)); }
            if (c == null) Console.WriteLine($"#{rec} chunk missing");
            else if (count == 0) Console.WriteLine($"#{rec} size {size} not a height payload");
            rec++; o += 19;
        }
        Console.WriteLine($"{tiles.Count} height tiles");
        var placed = new List<(TNode node, ushort[] h)>();
        // height at a world point from the finest placed tile covering it
        double? At(double x, double z, float maxSize)
        {
            (TNode node, ushort[] h) best = default; bool found = false;
            foreach (var p in placed) if (p.node.Size > maxSize && x >= p.node.X && x <= p.node.X + p.node.Size && z >= p.node.Z && z <= p.node.Z + p.node.Size && (!found || p.node.Size < best.node.Size)) { best = p; found = true; }
            if (!found) return null;
            double s = best.node.Size / 128.0;
            int cx = (int)Math.Round((x - best.node.X) / s) + 2, cz = (int)Math.Round((z - best.node.Z) / s) + 2;
            if (ROWS_DOWN) cz = 130 - (cz - 2);
            return best.h[cz * W + cx];
        }
        placed.Add((nodes[0], tiles[0].h));
        var used = new HashSet<TNode> { nodes[0] };
        for (int t = 1; t < tiles.Count; t++)
        {
            double bestErr = double.MaxValue; TNode bestNode = null;
            foreach (var n in nodes)
            {
                if (used.Contains(n)) continue;
                double s = n.Size / 128.0, err = 0; int cnt = 0;
                for (int j = 0; j <= 128; j += 8) for (int i = 0; i <= 128; i += 8)
                {
                    int row = ROWS_DOWN ? 128 - j : j;
                    var r = At(n.X + i * s, n.Z + j * s, n.Size);
                    if (r is null) continue;
                    err += Math.Abs(tiles[t].h[(row + 2) * W + i + 2] - r.Value); cnt++;
                }
                if (cnt > 100 && err / cnt < bestErr) { bestErr = err / cnt; bestNode = n; }
            }
            Console.WriteLine($"tile #{tiles[t].rec}.{tiles[t].sub} -> node {bestNode?.Size} ({bestNode?.X},{bestNode?.Z}) err {bestErr:F1}");
            if (bestNode != null) { placed.Add((bestNode, tiles[t].h)); used.Add(bestNode); }
        }
    }
    static bool ROWS_DOWN => Environment.GetEnvironmentVariable("ROWS_DOWN") == "1";
}
static partial class Program
{
    static List<(int rec, uint size, byte[] data)> TerrainRecords(AssetDatabase db, byte[] d)
    {
        var list = new List<(int, uint, byte[])>();
        int rec = 0;
        for (int o = 0x12000; o < d.Length; o++)
        {
            if (!(o + 20 <= d.Length && db.Chunks.ContainsKey(new Guid(new ReadOnlySpan<byte>(d, o + 4, 16))))) continue;
            list.Add((rec++, BitConverter.ToUInt32(d, o), db.GetChunkData(new Guid(new ReadOnlySpan<byte>(d, o + 4, 16)))));
            o += 19;
        }
        return list;
    }

    /// <summary>parentchild {res} {parent rec} {child rec} - does the child pack's every second sample equal a parent quadrant?</summary>
    static void RunParentChild(AssetDatabase db, string name, int parentRec, int childRec)
    {
        var d = db.GetResData(db.Res[name]);
        var recs = TerrainRecords(db, d);
        const int W = 133, T = 37759;
        var p = recs[parentRec].data; var c = recs[childRec].data;
        int P(int x, int y) => BitConverter.ToUInt16(p, (y * W + x) * 2);
        int C(int t, int x, int y) => BitConverter.ToUInt16(c, t * T + (y * W + x) * 2);
        for (int t = 0; t < 4; t++)
        {
            var res = new List<string>();
            foreach (var (qx, qy) in new[] { (0, 0), (1, 0), (1, 1), (0, 1) })
            {
                int exact = 0, total = 0; double err = 0;
                for (int j = 0; j <= 64; j++) for (int i = 0; i <= 64; i++)
                {
                    int pv = P(2 + qx * 64 + i, 2 + qy * 64 + j), cv = C(t, 2 + i * 2, 2 + j * 2);
                    total++; if (pv == cv) exact++; err += Math.Abs(pv - cv);
                }
                res.Add($"q({qx},{qy}) exact {100.0 * exact / total:F0}% err {err / total:F1}");
            }
            Console.WriteLine($"child {t}: " + string.Join(" | ", res));
        }
    }
}
