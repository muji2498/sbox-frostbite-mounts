using System;
using System.IO;
using System.Linq;
using Frostbite.IO;

static partial class Program
{
    /// <summary>
    /// sbdelta {superbundle} [bundle index] [bytes] - a non-cas superbundle's bundle entries in the base and patch tocs,
    /// and the start of one patched bundle's bytes in the patch .sb (to read its delta format).
    /// </summary>
    static void RunSbDelta(string superBundle, int pick, int bytes)
    {
        string Find(string ext)
        {
            for (int i = 0; i < 16; i++)
            {
                var p = Path.Combine(Root, $"Update/Xpack{i}/Data/{superBundle}.{ext}");
                if (File.Exists(p)) return p;
            }
            var b = Path.Combine(Root, $"Data/{superBundle}.{ext}");
            return File.Exists(b) ? b : null;
        }
        DbObject Toc(string path)
        {
            if (path is null || !File.Exists(path)) return null;
            var data = File.ReadAllBytes(path);
            uint magic = BitConverter.ToUInt32(data, 0);
            var r = new DataReader(data) { Position = magic is 0x01CED100 or 0x03CED100 or 0x00CED100 ? 0x22C : 0 };
            return DbObject.Read(r);
        }

        var baseToc = Toc(Find("toc"));
        var patchTocPath = Path.Combine(Root, $"Update/Patch/Data/{superBundle}.toc");
        var patchToc = Toc(patchTocPath);
        Console.WriteLine($"base {Find("toc")}  patch {(patchToc is null ? "none" : patchTocPath)}");
        foreach (var (label, toc) in new[] { ("base", baseToc), ("patch", patchToc) })
        {
            if (toc is null) continue;
            Console.WriteLine($"{label} toc fields: {string.Join(", ", toc.Fields.Keys)}");
            var bundles = toc.GetList("bundles").ToList();
            Console.WriteLine($"{label}: {bundles.Count} bundles, {toc.GetList("chunks").Count()} chunks");
            foreach (var b in bundles.Take(6))
                Console.WriteLine("  " + string.Join(" ", b.Fields.Select(kv => $"{kv.Key}={kv.Value}")));
        }

        if (patchToc is null) return;
        var deltas = patchToc.GetList("bundles").Where(b => b.Get<bool>("delta")).ToList();
        Console.WriteLine($"delta bundles: {deltas.Count}");
        if (deltas.Count == 0) return;
        var e = deltas[Math.Min(pick, deltas.Count - 1)];
        long offset = e.Get<long>("offset"); int size = (int)e.Get<long>("size");
        Console.WriteLine($"picked {e.Get<string>("id")} offset {offset} size {size}");
        var baseEntry = baseToc?.GetList("bundles").FirstOrDefault(b => b.Get<string>("id") == e.Get<string>("id"));
        if (baseEntry != null) Console.WriteLine($"base entry: offset {baseEntry.Get<long>("offset")} size {baseEntry.Get<long>("size")}");

        using var fs = File.OpenRead(Path.Combine(Root, $"Update/Patch/Data/{superBundle}.sb"));
        fs.Position = offset;
        var buf = new byte[Math.Min(size, bytes)];
        fs.ReadExactly(buf);
        for (int i = 0; i < buf.Length; i += 16)
            Console.WriteLine($"{i:X6}  {string.Join(" ", buf.Skip(i).Take(16).Select(x => x.ToString("X2")))}");
    }
}

static partial class Program
{
    /// <summary>sbpatch {superbundle} [bundle index] - rebuild one delta-patched bundle: header ops, then the data delta.</summary>
    static void RunSbPatch(string superBundle, int pick)
    {
        string Find(string ext)
        {
            for (int i = 0; i < 16; i++) { var p = Path.Combine(Root, $"Update/Xpack{i}/Data/{superBundle}.{ext}"); if (File.Exists(p)) return p; }
            return Path.Combine(Root, $"Data/{superBundle}.{ext}");
        }
        DbObject Toc(string path)
        {
            var data = File.ReadAllBytes(path);
            uint magic = BitConverter.ToUInt32(data, 0);
            return DbObject.Read(new DataReader(data) { Position = magic is 0x01CED100 or 0x03CED100 or 0x00CED100 ? 0x22C : 0 });
        }
        byte[] Read(string path, long offset, int size) { using var fs = File.OpenRead(path); fs.Position = offset; var b = new byte[size]; fs.ReadExactly(b); return b; }
        static uint BE(byte[] b, int o) => (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]);

        var patchToc = Toc(Path.Combine(Root, $"Update/Patch/Data/{superBundle}.toc"));
        var baseToc = Toc(Find("toc"));
        var entry = patchToc.GetList("bundles").Where(b => b.Get<bool>("delta")).ElementAt(pick);
        var id = entry.Get<string>("id");
        var baseEntry = baseToc.GetList("bundles").First(b => string.Equals(b.Get<string>("id"), id, StringComparison.OrdinalIgnoreCase));
        var patch = Read(Path.Combine(Root, $"Update/Patch/Data/{superBundle}.sb"), entry.Get<long>("offset"), (int)entry.Get<long>("size"));
        var bas = Read(Find("sb"), baseEntry.Get<long>("offset"), (int)baseEntry.Get<long>("size"));
        Console.WriteLine($"{id}: patch {patch.Length} base {bas.Length}; header u32s {BE(patch, 0)} {BE(patch, 4)} {BE(patch, 8)} {BE(patch, 12)}");

        int headerSection = (int)BE(patch, 8), dataSection = (int)BE(patch, 12);
        int baseHeader = (int)BE(bas, 0);
        int newHeader = (int)BE(patch, 16);

        // header: ops over the base header (after its size word)
        var header = new MemoryStream();
        header.Write(patch, 16, 4);
        int p = 20, end = 16 + headerSection, b = 4;
        var counts = new int[4];
        while (p < end)
        {
            uint op = BE(patch, p); p += 4;
            int kind = (int)(op >> 30), n = (int)(op & 0x3FFFFFFF);
            counts[kind]++;
            switch (kind)
            {
                case 0: header.Write(bas, b, n); b += n; break;
                case 1: b += n; break;
                case 2: header.Write(patch, p, n); p += n; break;
                default: Console.WriteLine($"unknown header op {op:X8} at {p - 4}"); return;
            }
        }
        Console.WriteLine($"header ops copy {counts[0]} skip {counts[1]} insert {counts[2]}; built {header.Length - 4} of {newHeader}, base consumed {b - 4} of {baseHeader}, ended at {p} of {end}");

        var bundle = Frostbite.FileSystem.BinaryBundle.Read(header.ToArray());
        long expected = bundle.Ebx.Sum(e => (long)e.OriginalSize) + bundle.Res.Sum(e => (long)e.OriginalSize) + bundle.Chunks.Sum(c => c.OriginalSize);
        Console.WriteLine($"parsed: {bundle.Ebx.Count} ebx, {bundle.Res.Count} res, {bundle.Chunks.Count} chunks; first ebx {bundle.Ebx.FirstOrDefault()?.Name}; data expected {expected}");
        foreach (var e in bundle.Ebx.Where(e => e.Name.EndsWith("xp1_001", StringComparison.OrdinalIgnoreCase)).Take(3)) Console.WriteLine($"  ebx {e.Name} {e.OriginalSize}");

        var baseData = bas.AsSpan(4 + baseHeader).ToArray();
        var delta = patch.AsSpan(16 + headerSection, dataSection).ToArray();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var data = CasBlocks.DecodePatched(baseData, delta);
        Console.WriteLine($"data: decoded {data.Length} (expected {expected}) in {sw.ElapsedMilliseconds} ms");
    }
}

static partial class Program
{
    /// <summary>sbskipped - the patch's delta entries that aren't rebuilt: chunks, and bundles without a base copy.</summary>
    static void RunSbSkipped()
    {
        var patchRoot = Path.Combine(Root, "Update/Patch/Data");
        int chunkDeltas = 0, noBase = 0;
        foreach (var tocPath in Directory.EnumerateFiles(patchRoot, "*.toc", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(patchRoot, tocPath).Replace(Path.DirectorySeparatorChar, '/')[..^4];
            DbObject Toc(string path)
            {
                if (!File.Exists(path)) return null;
                var data = File.ReadAllBytes(path);
                uint magic = BitConverter.ToUInt32(data, 0);
                return DbObject.Read(new DataReader(data) { Position = magic is 0x01CED100 or 0x03CED100 or 0x00CED100 ? 0x22C : 0 });
            }
            var patch = Toc(tocPath);
            if (patch is null || patch.Get<bool>("cas")) continue;
            string basePath = null;
            for (int i = 0; i < 16 && basePath is null; i++) { var p = Path.Combine(Root, $"Update/Xpack{i}/Data/{rel}.toc"); if (File.Exists(p)) basePath = p; }
            basePath ??= Path.Combine(Root, $"Data/{rel}.toc");
            var baseToc = Toc(basePath);
            var ids = new System.Collections.Generic.HashSet<string>(baseToc?.GetList("bundles").Select(b => b.Get<string>("id")) ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            int c = patch.GetList("chunks").Count(x => x.Get<bool>("delta"));
            var missing = patch.GetList("bundles").Where(b => b.Get<bool>("delta") && !ids.Contains(b.Get<string>("id"))).Select(b => b.Get<string>("id")).ToList();
            chunkDeltas += c; noBase += missing.Count;
            if (c > 0 || missing.Count > 0) Console.WriteLine($"{rel}: {c} delta chunks, {missing.Count} delta bundles without base {string.Join(", ", missing.Take(3))}");
        }
        Console.WriteLine($"total: {chunkDeltas} delta chunks, {noBase} bundles without base");
    }
}
