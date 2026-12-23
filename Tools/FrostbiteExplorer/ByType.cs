using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;
static partial class Program
{
    static string TypeCachePath => Path.Combine(Path.GetTempPath(), $"{Game}_ebx_index.tsv");

    // "type<TAB>fileGuid<TAB>name" for every EBX (header read only), cached on disk
    static IEnumerable<(string Type, Guid File, string Name)> EbxIndex(AssetDatabase db)
    {
        if (!File.Exists(TypeCachePath))
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            using var w = new StreamWriter(TypeCachePath);
            foreach (var e in db.Ebx.Values)
            {
                string t = "?"; Guid g = Guid.Empty;
                try { var r = new EbxReader(db.GetEbxData(e)); t = r.RootType; g = r.FileGuid; } catch { }
                w.WriteLine($"{t}\t{g}\t{e.Name}");
            }
            Console.WriteLine($"index built in {sw.Elapsed.TotalSeconds:F0}s");
        }
        foreach (var line in File.ReadLines(TypeCachePath))
        {
            var p = line.Split('\t');
            yield return (p[0], Guid.Parse(p[1]), p[2]);
        }
    }

    static Dictionary<Guid, string> _fileNames;
    static string FileName(AssetDatabase db, Guid g)
    {
        _fileNames ??= EbxIndex(db).GroupBy(x => x.File).ToDictionary(x => x.Key, x => x.First().Name);
        return _fileNames.TryGetValue(g, out var n) ? n : g.ToString();
    }

    static void RunByType(AssetDatabase db, string type)
    {
        foreach (var e in EbxIndex(db).Where(e => e.Type == type)) Console.WriteLine($"{e.Type}\t{e.Name}");
    }

    // show pointer/array-of-pointer fields of object #index with resolved external names
    static void RunRefs(AssetDatabase db, string name, int index)
    {
        var part = new EbxReader(db.GetEbxData(name)).ReadPartition();
        var o = part.Objects[index];
        Console.WriteLine($"[{index}] {o.Type}");
        void Show(string key, object v, string indent)
        {
            switch (v)
            {
                case EbxPointer p when p.External != null: Console.WriteLine($"{indent}{key} -> {FileName(db, p.External.Value.FileGuid)}"); break;
                case EbxPointer p when p.Internal != null: Console.WriteLine($"{indent}{key} -> internal {p.Internal.Type}"); break;
                case EbxObject s: foreach (var kv in s.Fields) Show($"{key}.{kv.Key}", kv.Value, indent); break;
                case List<object> l: for (int i = 0; i < l.Count && i < 12; i++) Show($"{key}[{i}]", l[i], indent); break;
                case ulong u when u != 0: Console.WriteLine($"{indent}{key} = res 0x{u:X16} {(db.ResByRid.TryGetValue(u, out var r) ? r.Name : "")}"); break;
            }
        }
        foreach (var kv in o.Fields) Show(kv.Key, kv.Value, "  ");
    }
}
