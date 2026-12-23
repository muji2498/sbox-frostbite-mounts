using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Frostbite;
using Frostbite.Levels;
using Frostbite.Ebx;

static partial class Program
{
    /// <summary>enlightentable {level} [lighting res] - the Enlighten database's instance table (atlas scale and offset by id),
    /// and which hashes of the level's mesh names its ids match.</summary>
    static void RunEnlightenTable(AssetDatabase db, string level, string resName)
    {
        resName ??= $"{Path.GetDirectoryName(level)!.Replace('\\', '/')}/lighting/{Path.GetFileName(level)}_enlighten";
        var data = db.GetResData(db.Res[resName]);
        int width = BitConverter.ToInt32(data, 0), height = BitConverter.ToInt32(data, 4), count = BitConverter.ToInt32(data, 8);
        long tableAt = BitConverter.ToInt64(data, 0x10);
        Console.WriteLine($"{resName}: atlas {width}x{height}, {count} entries at 0x{tableAt:X}");
        var ids = new List<uint>();
        for (int i = 0; i < count; i++)
        {
            int at = (int)tableAt + i * 48;
            var f = Enumerable.Range(0, 6).Select(k => BitConverter.ToSingle(data, at + k * 4)).ToArray();
            uint id = BitConverter.ToUInt32(data, at + 32);
            ids.Add(id);
            if (i < 8 || i == count - 1) Console.WriteLine($"  [{i}] id {id:X8} m [{f[0]:0.#####} {f[1]:0.#####} {f[2]:0.#####} {f[3]:0.#####}] t ({f[4]:0.#####}, {f[5]:0.#####}) tail {Convert.ToHexString(data, at + 24, 24)}");
        }
        Console.WriteLine($"  unique ids {ids.Distinct().Count()} of {ids.Count}, sorted {ids.SequenceEqual(ids.OrderBy(x => x))}");

        var idSet = ids.ToHashSet();
        var lr = LevelReader.Read(db, level);
        var names = lr.Meshes.Select(m => m.Mesh).Distinct().ToList();
        static uint Djb(string s) { uint h = 5381; foreach (var c in s.ToLowerInvariant()) h = (h * 33) ^ c; return h; }
        static uint Fnv(string s) { uint h = 2166136261; foreach (var c in s.ToLowerInvariant()) { h ^= c; h *= 16777619; } return h; }
        foreach (var (label, hash) in new (string, Func<string, uint>)[] { ("djb", Djb), ("fnv1a", Fnv) })
        {
            int hit = names.Count(n => idSet.Contains(hash(n)));
            Console.WriteLine($"  {label} of {names.Count} mesh names: {hit} match");
        }
        Console.WriteLine($"  level mesh instances {lr.Meshes.Count}, distinct meshes {names.Count}");

        // Instance guids of every object in the level's partitions, folded to 32 bits a few ways.
        var root = Path.GetDirectoryName(level)!.Replace('\\', '/') + "/";
        var guids = new List<(Guid Guid, string Type, string Partition)>();
        foreach (var name in db.Ebx.Keys.Where(n => n.StartsWith(root, StringComparison.OrdinalIgnoreCase)))
        {
            EbxPartition p; try { p = db.GetPartition(name); } catch { continue; }
            if (p is null) continue;
            foreach (var o in p.Objects) if (o.InstanceGuid != Guid.Empty) guids.Add((o.InstanceGuid, o.Type, name));
        }
        Console.WriteLine($"  {guids.Count} instance guids under {root}");
        var folds = new (string, Func<Guid, uint>)[]
        {
            ("dword0", g => BitConverter.ToUInt32(g.ToByteArray(), 0)),
            ("dword1", g => BitConverter.ToUInt32(g.ToByteArray(), 4)),
            ("dword2", g => BitConverter.ToUInt32(g.ToByteArray(), 8)),
            ("dword3", g => BitConverter.ToUInt32(g.ToByteArray(), 12)),
            ("xor", g => { var b = g.ToByteArray(); return BitConverter.ToUInt32(b, 0) ^ BitConverter.ToUInt32(b, 4) ^ BitConverter.ToUInt32(b, 8) ^ BitConverter.ToUInt32(b, 12); }),
            ("djb str", g => Djb(g.ToString())),
            ("fnv1a str", g => Fnv(g.ToString())),
            ("fnv1a bytes", g => { uint h = 2166136261; foreach (var b in g.ToByteArray()) { h ^= b; h *= 16777619; } return h; }),
        };
        foreach (var (label, fold) in folds)
        {
            var hits = guids.Where(g => idSet.Contains(fold(g.Guid))).ToList();
            Console.WriteLine($"  {label}: {hits.Count} match" + (hits.Count > 0 ? $" (e.g. {string.Join(", ", hits.Select(h => h.Type).GroupBy(t => t).Select(g => $"{g.Key} x{g.Count()}").Take(4))})" : ""));
        }

        // The ids as raw 32-bit values anywhere in the level's partitions, its meshes' resources and their LOD buffers.
        int Scan(byte[] bytes)
        {
            if (bytes is null) return 0;
            int n = 0;
            for (int p = 0; p + 4 <= bytes.Length; p++) if (idSet.Contains(BitConverter.ToUInt32(bytes, p))) n++;
            return n;
        }
        var ebxHits = db.Ebx.Keys.Where(n => n.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            .Select(n => (n, Scan(db.GetEbxData(n)))).Where(x => x.Item2 > 0).OrderByDescending(x => x.Item2).ToList();
        Console.WriteLine($"  raw ids in {root} partitions: {ebxHits.Sum(x => x.Item2)} in {ebxHits.Count}" + string.Join("", ebxHits.Take(5).Select(x => $"\n    {x.n}: {x.Item2}")));
        int meshHits = 0, lodHits = 0, scanned = 0;
        foreach (var mesh in names)
        {
            if (!db.Res.TryGetValue(mesh, out var info)) continue;
            scanned++;
            meshHits += Scan(db.GetResData(info));
        }
        Console.WriteLine($"  raw ids in {scanned} mesh resources: {meshHits}");
    }
}
